using System.Net;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Reports;

/// <summary>Who may read the reports: only a System Admin with a session, and not while the password is still temporary.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class ReportAccessTests(TestDatabaseFixture database) : ReportTestBase(database)
{
    private static readonly string[] Routes =
    [
        "/api/admin/security/incidents",
        "/api/admin/security/login-attempts",
        "/api/admin/security/audit-logs",
        "/api/admin/reports/access",
        "/api/admin/reports/access.csv",
    ];

    [DbFact]
    public async Task Anonymous_callers_get_401_on_every_report_route()
    {
        using var anonymous = NewClient();

        foreach (var route in Routes)
        {
            (await StatusOfAsync(route, anonymous)).ShouldBe(HttpStatusCode.Unauthorized, route);
        }
    }

    [DbFact]
    public async Task Every_other_role_gets_403_and_no_report_audit_row_is_written()
    {
        foreach (var role in new[] { RoleNames.Student, RoleNames.TA, RoleNames.Lecturer, RoleNames.CourseDirector, RoleNames.StudentsAdmin })
        {
            using var client = (await NewUserLoggedInAsync($"{role.ToLowerInvariant()}.reader@example.edu", role)).Client;
            foreach (var route in Routes)
            {
                (await StatusOfAsync(route, client)).ShouldBe(HttpStatusCode.Forbidden, $"{role}: {route}");
            }
        }

        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.ReportView || a.Action == AuditActions.ReportExport))).ShouldBe(0);
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.AccessDenied))).ShouldBe(5 * Routes.Length);
    }

    [DbFact]
    public async Task A_system_admin_gets_200_with_no_store_on_every_report_route()
    {
        foreach (var route in Routes)
        {
            using var response = await Admin.GetAsync(route);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, route);
            response.Headers.CacheControl?.NoStore.ShouldBeTrue(route);
        }
    }

    [DbFact]
    public async Task A_system_admin_with_a_temporary_password_is_blocked_by_the_must_change_gate()
    {
        await TestAccounts.CreateWithTemporaryPasswordAsync(
            Factory, "temp.admin@example.edu", Now.AddHours(72), fullName: "Temp Admin", roles: RoleNames.SystemAdmin);
        using var temp = NewClient();
        (await temp.LoginAsync("temp.admin@example.edu", TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        foreach (var route in Routes)
        {
            using var response = await temp.GetAsync(route);
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, route);
            (await ApiClientRead(response)).GetProperty("code").GetString().ShouldBe("password.change_required");
        }

        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.ReportView || a.Action == AuditActions.ReportExport))).ShouldBe(0);
    }

    private static Task<System.Text.Json.JsonElement> ApiClientRead(HttpResponseMessage response) => ApiClient.ReadAsync(response);
}
