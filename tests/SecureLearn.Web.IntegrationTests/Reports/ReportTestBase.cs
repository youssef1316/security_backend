using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Courses;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Reports;

/// <summary>
/// Helpers for the System Admin report (S11) tests: a signed-in System Admin, direct inserts of login attempts, audit rows and
/// sessions at chosen times (so windows, bursts and ordering are exact), and small GET helpers.
/// </summary>
public abstract class ReportTestBase(TestDatabaseFixture database) : CourseTestBase(database)
{
    protected const string AdminAddress = "report.admin@example.edu";

    protected ApiClient Admin { get; private set; } = null!;
    protected Guid AdminId { get; private set; }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        (Admin, AdminId) = await NewAdminAsync(AdminAddress);
    }

    public override Task DisposeAsync()
    {
        Admin.Dispose();
        return base.DisposeAsync();
    }

    protected DateTimeOffset Now => Factory.Clock.UtcNow;

    protected static string Iso(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A window query string around "now": from a day ago to an hour ahead.</summary>
    protected string Around() => $"from={Iso(Now.AddDays(-1))}&to={Iso(Now.AddHours(1))}";

    protected static readonly System.Net.IPAddress IpA = System.Net.IPAddress.Parse("203.0.113.10");
    protected static readonly System.Net.IPAddress IpB = System.Net.IPAddress.Parse("203.0.113.20");
    protected static readonly System.Net.IPAddress IpC = System.Net.IPAddress.Parse("198.51.100.30");

    protected async Task SeedAsync(params object[] entities)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.AddRange(entities);
        await db.SaveChangesAsync();
    }

    protected static LoginAttempt Fail(string email, System.Net.IPAddress? ip, DateTimeOffset at, string reason = "bad_password") =>
        LoginAttempt.Failure(email, ip, reason, at);

    protected static LoginAttempt Ok(string email, System.Net.IPAddress? ip, DateTimeOffset at) => LoginAttempt.Success(email, ip, at);

    protected static AuditLog Audit(
        string action, DateTimeOffset at, Guid? userId = null, string? entityType = null, string? entityId = null,
        string? oldValues = null, string? newValues = null, System.Net.IPAddress? ip = null, string? correlationId = null) =>
        AuditLog.Record(action, at, userId, entityType, entityId, oldValues, newValues, ip, correlationId);

    protected static UserSession Session(Guid userId, System.Net.IPAddress? ip, DateTimeOffset at) =>
        UserSession.Start(
            userId, Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"), ip, "test-agent", at, at.AddHours(8));

    protected async Task<JsonElement> OkJsonAsync(string url, ApiClient? client = null)
    {
        using var response = await (client ?? Admin).GetAsync(url);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await ApiClient.ReadAsync(response);
    }

    protected async Task<HttpStatusCode> StatusOfAsync(string url, ApiClient? client = null)
    {
        using var response = await (client ?? Admin).GetAsync(url);
        return response.StatusCode;
    }

    protected static string[] Strings(JsonElement page, string property) =>
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty(property).GetString() ?? "(null)").ToArray();
}
