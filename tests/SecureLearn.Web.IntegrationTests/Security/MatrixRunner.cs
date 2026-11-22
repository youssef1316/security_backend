using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Domain.Constants;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Infrastructure;

namespace SecureLearn.Web.IntegrationTests.Security;

/// <summary>
/// A running app with one signed-in client per role and two offerings: <see cref="OfferingIn"/> (the Student is enrolled, the TA
/// and the Lecturer are staff, the Course Director directs it) and <see cref="OfferingOut"/> (nobody in the test is linked to it).
/// </summary>
internal sealed class MatrixWorld
{
    public required DbAppFactory Factory { get; init; }

    public required Guid OfferingIn { get; init; }

    public required Guid OfferingOut { get; init; }

    /// <summary>A browser with no session that already holds a CSRF token.</summary>
    public required ApiClient Anonymous { get; init; }

    /// <summary>One shared, signed-in client for each of the six roles (key = role name).</summary>
    public required IReadOnlyDictionary<string, ApiClient> Clients { get; init; }

    /// <summary>A brand-new login for a role (used by the requests that end the session).</summary>
    public required Func<string, Task<ApiClient>> FreshLoginAsync { get; init; }
}

internal sealed record MatrixResult(int Checks, IReadOnlyList<string> Failures);

/// <summary>
/// Sends every cell of <see cref="PrivilegeMatrix"/> to the real app and compares the answer. An <c>A</c> cell passes when the
/// request got through authorization; the discriminator is the audit trail: every authorization refusal (403 or a "not linked"
/// 404) writes exactly one <c>access.denied</c> row with the status, a business 404 writes none, and an anonymous 401 writes none.
/// Failures are collected (not thrown at the first one) so one run lists every wrong cell.
/// </summary>
internal static class MatrixRunner
{
    public static async Task<MatrixResult> RunAsync(MatrixWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);

        var failures = new List<string>();
        var checks = 0;
        var unknown = Guid.CreateVersion7().ToString("D"); // an id no row has

        await using var scope = world.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var lastDeniedId = await db.AuditLogs.AsNoTracking().Where(a => a.Action == AuditActions.AccessDenied)
            .Select(a => (long?)a.Id).MaxAsync() ?? 0;

        foreach (var row in PrivilegeMatrix.Rows)
        {
            var scopes = new List<(string Name, Guid Offering, string Expected)> { ("in scope", world.OfferingIn, row.InScope) };
            if (row.OutOfScope is not null)
            {
                scopes.Add(("out of scope", world.OfferingOut, row.OutOfScope));
            }

            foreach (var (scopeName, offering, expected) in scopes)
            {
                var url = row.Template
                    .Replace("{o}", offering.ToString("D"), StringComparison.Ordinal)
                    .Replace("{x}", unknown, StringComparison.Ordinal)
                    .Replace("{adminRole}", RoleNames.CourseDirector, StringComparison.Ordinal)
                    .Replace("{staffRole}", RoleNames.TA, StringComparison.Ordinal);

                for (var i = 0; i < PrivilegeMatrix.Roles.Length; i++)
                {
                    var role = PrivilegeMatrix.Roles[i];
                    var want = expected[i];
                    var cell = $"{row} [{scopeName}] as {role}";

                    ApiClient client;
                    var disposeClient = false;
                    if (role == PrivilegeMatrix.Anonymous)
                    {
                        client = world.Anonymous;
                    }
                    else if (row.EndsSession)
                    {
                        client = await world.FreshLoginAsync(role);
                        disposeClient = true;
                    }
                    else
                    {
                        client = world.Clients[role];
                    }

                    try
                    {
                        using var response = await SendAsync(client, row, url);
                        var status = (int)response.StatusCode;

                        var denied = await db.AuditLogs.AsNoTracking()
                            .Where(a => a.Action == AuditActions.AccessDenied && a.Id > lastDeniedId)
                            .OrderBy(a => a.Id)
                            .Select(a => new { a.Id, a.NewValues })
                            .ToListAsync();
                        if (denied.Count > 0)
                        {
                            lastDeniedId = denied[^1].Id;
                        }

                        checks++;
                        var problem = Judge(want, status, denied.Select(d => DeniedStatus(d.NewValues)).ToList());
                        if (problem is not null)
                        {
                            failures.Add($"{cell}: expected {want} ({Describe(want)}), {problem}");
                        }
                    }
                    finally
                    {
                        if (disposeClient)
                        {
                            client.Dispose();
                        }
                    }
                }
            }
        }

        return new MatrixResult(checks, failures);
    }

    private static Task<HttpResponseMessage> SendAsync(ApiClient client, MatrixRow row, string url)
    {
        var method = new HttpMethod(row.Method);
        return row.Body switch
        {
            MatrixBody.None => client.SendAsync(method, url),
            MatrixBody.Json => client.SendAsync(method, url, new { }),
            MatrixBody.Multipart => SendMultipartAsync(client, method, url),
            _ => throw new ArgumentOutOfRangeException(nameof(row)),
        };
    }

    private static async Task<HttpResponseMessage> SendMultipartAsync(ApiClient client, HttpMethod method, string url)
    {
        using var content = new MultipartFormDataContent();
        return await client.SendContentAsync(method, url, content);
    }

    /// <summary>Returns null when the answer is what the cell expects, otherwise what was wrong.</summary>
    private static string? Judge(char want, int status, List<int?> deniedStatuses)
    {
        var got = $"got {status} with {deniedStatuses.Count} access.denied row(s)";
        switch (want)
        {
            case 'U':
                return status == 401 && deniedStatuses.Count == 0 ? null : got;
            case 'F':
                return status == 403 && deniedStatuses is [403] ? null : got;
            case 'N':
                return status == 404 && deniedStatuses is [404] ? null : got;
            case 'A':
                return status is not (401 or 403 or 429) && status < 500 && deniedStatuses.Count == 0 ? null : got;
            default:
                return $"unknown expectation letter '{want}'";
        }
    }

    private static string Describe(char want) => want switch
    {
        'U' => "401 no session",
        'F' => "403 refused",
        'N' => "404 not linked",
        _ => "authorization passed",
    };

    // The access.denied audit row keeps the HTTP status it answered with in its new values.
    private static int? DeniedStatus(string? newValues)
    {
        if (newValues is null)
        {
            return null;
        }

        using var json = JsonDocument.Parse(newValues);
        return json.RootElement.TryGetProperty("status", out var status) && status.TryGetInt32(out var value) ? value : null;
    }
}
