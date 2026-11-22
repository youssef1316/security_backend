using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Admin;

/// <summary>POST /api/admin/users/{id}/sessions/revoke (forced logout).</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class AdminSessionsTests(TestDatabaseFixture database) : AdminTestBase(database)
{
    [DbFact]
    public async Task Revoking_a_users_sessions_logs_them_out_everywhere_and_audits_the_count()
    {
        var (admin, adminId) = await NewAdminAsync();
        using var adminClient = admin;
        var memberId = await TestAccounts.CreateAsync(Factory, "member@example.edu", TestAccounts.StrongPassword, "Member One", true, RoleNames.Student);
        using var laptop = NewClient();
        using var phone = NewClient();
        (await laptop.LoginAsync("member@example.edu", TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        (await phone.LoginAsync("member@example.edu", TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        using var response = await adminClient.PostAsync($"/api/admin/users/{memberId}/sessions/revoke");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(response)).GetProperty("revokedCount").GetInt32().ShouldBe(2);
        (await laptop.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await phone.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await adminClient.GetAsync("/api/admin/users")).StatusCode.ShouldBe(HttpStatusCode.OK); // the admin's own session is untouched

        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.SessionRevoke));
        audit.UserId.ShouldBe(adminId);
        audit.EntityId.ShouldBe(memberId.ToString());
        var values = JsonDocument.Parse(audit.NewValues!).RootElement;
        values.GetProperty("count").GetInt32().ShouldBe(2);
        values.GetProperty("reason").GetString().ShouldBe("admin_revoke");

        // The account itself is fine: the user can log in again, and a second revoke ends that one new session.
        using var again = NewClient();
        (await again.LoginAsync("member@example.edu", TestAccounts.StrongPassword)).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var second = await adminClient.PostAsync($"/api/admin/users/{memberId}/sessions/revoke");
        (await ApiClient.ReadAsync(second)).GetProperty("revokedCount").GetInt32().ShouldBe(1);
    }

    [DbFact]
    public async Task Revoking_the_sessions_of_a_user_with_none_is_ok_with_a_zero_count()
    {
        using var admin = (await NewAdminAsync()).Client;
        var memberId = await TestAccounts.CreateAsync(Factory, "member@example.edu", null, "Member One");

        using var response = await admin.PostAsync($"/api/admin/users/{memberId}/sessions/revoke");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(response)).GetProperty("revokedCount").GetInt32().ShouldBe(0);
    }
}
