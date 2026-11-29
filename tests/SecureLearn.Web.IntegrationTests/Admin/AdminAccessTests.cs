using System.Net;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Admin;

/// <summary>Who may call /api/admin/users*: only a System Admin with a session and a CSRF token.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class AdminAccessTests(TestDatabaseFixture database) : AdminTestBase(database)
{
    private static readonly Guid SomeUser = Guid.NewGuid();

    // Every /api/admin/users route (method, url, body). The ids are random: authorization answers before any lookup.
    private static readonly (HttpMethod Method, string Url, object? Body)[] Routes =
    [
        (HttpMethod.Get, "/api/admin/users", null),
        (HttpMethod.Post, "/api/admin/users", new { email = "x@example.edu", fullName = "X Y", role = "Student" }),
        (HttpMethod.Patch, $"/api/admin/users/{SomeUser}", new { fullName = "Other Name" }),
        (HttpMethod.Post, $"/api/admin/users/{SomeUser}/roles", new { role = "SystemAdmin" }),
        (HttpMethod.Delete, $"/api/admin/users/{SomeUser}/roles/SystemAdmin", null),
        (HttpMethod.Post, $"/api/admin/users/{SomeUser}/sessions/revoke", new { }),
        (HttpMethod.Post, $"/api/admin/users/{SomeUser}/temporary-password", new { }),
        (HttpMethod.Delete, $"/api/admin/users/{SomeUser}", null),
    ];

    [DbFact]
    public async Task Anonymous_callers_get_401_on_every_admin_route()
    {
        using var anonymous = NewClient();

        foreach (var (method, url, body) in Routes)
        {
            using var response = await anonymous.SendAsync(method, url, body, withCsrf: false);
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, $"{method} {url}");
        }
    }

    [DbFact]
    public async Task Every_other_role_gets_403_on_every_admin_route_and_nothing_changes()
    {
        var victim = await TestAccounts.CreateAsync(Factory, "victim@example.edu", null, "Victim Person", true, RoleNames.Student);
        var before = await QueryAsync(db => db.Users.CountAsync());

        var others = new[] { RoleNames.Student, RoleNames.TA, RoleNames.Lecturer, RoleNames.CourseDirector, RoleNames.StudentsAdmin };
        foreach (var role in others)
        {
            using var client = (await NewUserLoggedInAsync($"{role.ToLowerInvariant()}@example.edu", role)).Client;
            foreach (var (method, url, body) in Routes)
            {
                // Same routes but aimed at a real user, to prove it is the role gate and not a missing record.
                var target = url.Replace(SomeUser.ToString(), victim.ToString(), StringComparison.Ordinal);
                using var response = await client.SendAsync(method, target, body);
                response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{role}: {method} {url}");
            }
        }

        (await QueryAsync(db => db.Users.CountAsync())).ShouldBe(before + others.Length); // only the 5 login users were added by the test itself
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.UserCreate || a.Action == AuditActions.RoleAssign
            || a.Action == AuditActions.RoleRevoke || a.Action == AuditActions.UserUpdate))).ShouldBe(0);
        (await QueryAsync(db => db.Users.SingleAsync(u => u.Id == victim))).FullName.ShouldBe("Victim Person");
    }

    [DbFact]
    public async Task A_missing_csrf_token_is_400_on_every_unsafe_admin_route()
    {
        using var admin = (await NewAdminAsync()).Client;
        var victim = await TestAccounts.CreateAsync(Factory, "victim@example.edu", null, "Victim Person", true, RoleNames.Student);

        foreach (var (method, url, body) in Routes.Where(r => r.Method != HttpMethod.Get))
        {
            var target = url.Replace(SomeUser.ToString(), victim.ToString(), StringComparison.Ordinal);
            using var response = await admin.SendAsync(method, target, body, withCsrf: false);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, $"{method} {url}");
        }

        (await QueryAsync(db => db.Users.CountAsync())).ShouldBe(2); // admin + victim: nothing was created
    }

    [DbFact]
    public async Task Unknown_user_ids_are_404_for_every_route_that_takes_one()
    {
        using var admin = (await NewAdminAsync()).Client;

        foreach (var (method, url, body) in Routes.Skip(2))
        {
            using var response = await admin.SendAsync(method, url, body);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, $"{method} {url}");
        }
    }
}
