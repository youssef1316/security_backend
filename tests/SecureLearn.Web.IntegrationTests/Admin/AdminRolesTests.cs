using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Admin;

/// <summary>POST /api/admin/users/{id}/roles and DELETE /api/admin/users/{id}/roles/{role}.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class AdminRolesTests(TestDatabaseFixture database) : AdminTestBase(database)
{
    private Task<int> RoleRowCountAsync(Guid userId) => QueryAsync(db => db.UserRoles.CountAsync(r => r.UserId == userId));

    [DbTheory]
    [InlineData(RoleNames.CourseDirector)]
    [InlineData(RoleNames.Lecturer)]
    [InlineData(RoleNames.StudentsAdmin)]
    [InlineData(RoleNames.SystemAdmin)]
    public async Task A_system_admin_can_assign_course_director_lecturer_students_admin_and_system_admin(string role)
    {
        var (admin, adminId) = await NewAdminAsync();
        using var _ = admin;
        var memberId = await TestAccounts.CreateAsync(Factory, "member@example.edu", TestAccounts.StrongPassword, "Member One", true, RoleNames.Student);

        // D103: the CourseDirector role needs a department; the others take none.
        var departmentId = await SeedDepartmentAsync();
        object body = role == RoleNames.CourseDirector ? new { role, departmentId } : new { role };
        using var response = await admin.PostAsync($"/api/admin/users/{memberId}/roles", body);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var roles = (await ApiClient.ReadAsync(response)).GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("role").GetString()!).Order().ToList();
        roles.ShouldBe(new[] { role, RoleNames.Student }.Order().ToList());

        var row = await QueryAsync(async db =>
        {
            var roleId = await db.Roles.Where(r => r.Name == role).Select(r => r.Id).SingleAsync();
            return await db.UserRoles.AsNoTracking().SingleAsync(r => r.UserId == memberId && r.RoleId == roleId);
        });
        row.ScopeId.ShouldBe(Guid.Empty);
        row.AssignedBy.ShouldBe(adminId);
        row.ValidUntil.ShouldBeNull();

        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.RoleAssign));
        audit.UserId.ShouldBe(adminId);
        audit.EntityId.ShouldBe(memberId.ToString());
        JsonDocument.Parse(audit.NewValues!).RootElement.GetProperty("globalRoles").EnumerateArray().Select(e => e.GetString()).ShouldContain(role);
        JsonDocument.Parse(audit.OldValues!).RootElement.GetProperty("globalRoles").EnumerateArray().Select(e => e.GetString()).ShouldNotContain(role);
    }

    [DbFact]
    public async Task A_newly_assigned_system_admin_can_use_the_admin_routes_after_logging_in()
    {
        using var admin = (await NewAdminAsync()).Client;
        var memberId = await TestAccounts.CreateAsync(Factory, "member@example.edu", TestAccounts.StrongPassword, "Member One", true, RoleNames.Student);
        using var member = NewClient();
        (await member.LoginAsync("member@example.edu", TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        (await member.GetAsync("/api/admin/users")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        (await admin.PostAsync($"/api/admin/users/{memberId}/roles", new { role = "SystemAdmin" })).StatusCode.ShouldBe(HttpStatusCode.OK);

        using var again = NewClient();
        (await again.LoginAsync("member@example.edu", TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        (await again.GetAsync("/api/admin/users")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [DbFact]
    public async Task A_system_admin_cannot_assign_ta_student_or_unknown_roles()
    {
        using var admin = (await NewAdminAsync()).Client;
        var memberId = await TestAccounts.CreateAsync(Factory, "member@example.edu", TestAccounts.StrongPassword, "Member One");

        foreach (var role in new string?[] { "TA", "Student", "Wizard", "systemadmin", "", null })
        {
            var row = $"role={role ?? "null"}";
            using var response = await admin.PostAsync($"/api/admin/users/{memberId}/roles", new { role });

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, row);
            (await ApiClient.ReadAsync(response)).GetProperty("errors").TryGetProperty("role", out _).ShouldBeTrue(row);
            (await RoleRowCountAsync(memberId)).ShouldBe(0, row); // nothing was written
            (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.RoleAssign))).ShouldBe(0, row);
        }
    }

    [DbFact]
    public async Task Assigning_twice_is_409_and_a_deactivated_account_cannot_receive_a_role()
    {
        using var admin = (await NewAdminAsync()).Client;
        var memberId = await TestAccounts.CreateAsync(Factory, "member@example.edu", TestAccounts.StrongPassword, "Member One");
        var offId = await TestAccounts.CreateAsync(Factory, "off@example.edu", TestAccounts.StrongPassword, "Off Person", active: false);

        var departmentId = await SeedDepartmentAsync();
        (await admin.PostAsync($"/api/admin/users/{memberId}/roles", new { role = "CourseDirector", departmentId })).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var twice = await admin.PostAsync($"/api/admin/users/{memberId}/roles", new { role = "CourseDirector", departmentId });
        using var inactive = await admin.PostAsync($"/api/admin/users/{offId}/roles", new { role = "CourseDirector", departmentId });

        twice.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        inactive.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await RoleRowCountAsync(memberId)).ShouldBe(1);
        (await RoleRowCountAsync(offId)).ShouldBe(0);
    }

    // ---------- revoke ----------

    [DbFact]
    public async Task Revoking_a_role_ends_it_keeps_the_row_ends_the_sessions_and_audits()
    {
        var (admin, adminId) = await NewAdminAsync();
        using var adminClient = admin;
        var (member, memberId) = await NewUserLoggedInAsync("director@example.edu", RoleNames.CourseDirector);
        using var memberClient = member;
        var stampBefore = (await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == memberId))).SecurityStamp;

        using var response = await adminClient.DeleteAsync($"/api/admin/users/{memberId}/roles/CourseDirector");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var row = await QueryAsync(db => db.UserRoles.AsNoTracking().SingleAsync(r => r.UserId == memberId)); // still there
        row.ValidUntil.ShouldNotBeNull();
        row.ValidUntil!.Value.ShouldBeLessThanOrEqualTo(Factory.Clock.UtcNow);
        row.IsValidAt(Factory.Clock.UtcNow).ShouldBeFalse();
        (await memberClient.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized); // sessions ended at once
        (await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == memberId))).SecurityStamp.ShouldNotBe(stampBefore);

        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.RoleRevoke));
        audit.UserId.ShouldBe(adminId);
        audit.EntityId.ShouldBe(memberId.ToString());
        JsonDocument.Parse(audit.OldValues!).RootElement.GetProperty("globalRoles").EnumerateArray().Select(e => e.GetString()).ShouldContain("CourseDirector");
        JsonDocument.Parse(audit.NewValues!).RootElement.GetProperty("globalRoles").GetArrayLength().ShouldBe(0);

        // The user no longer lists the role, and can be given it again (the same row is reused: one row only).
        var list = await ApiClient.ReadAsync(await adminClient.GetAsync("/api/admin/users?q=director"));
        list.GetProperty("items")[0].GetProperty("roles").GetArrayLength().ShouldBe(0);
        var departmentId = await SeedDepartmentAsync();
        (await adminClient.PostAsync($"/api/admin/users/{memberId}/roles", new { role = "CourseDirector", departmentId })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await RoleRowCountAsync(memberId)).ShouldBe(1);
        (await QueryAsync(db => db.UserRoles.AsNoTracking().SingleAsync(r => r.UserId == memberId))).ValidUntil.ShouldBeNull();
    }

    [DbFact]
    public async Task Revoking_a_role_the_user_does_not_hold_is_404_and_revoking_ta_or_student_is_400()
    {
        using var admin = (await NewAdminAsync()).Client;
        var memberId = await TestAccounts.CreateAsync(Factory, "member@example.edu", TestAccounts.StrongPassword, "Member One", true, RoleNames.Lecturer);

        using var notHeld = await admin.DeleteAsync($"/api/admin/users/{memberId}/roles/StudentsAdmin");
        notHeld.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        foreach (var role in new[] { "TA", "Student", "Wizard" })
        {
            using var response = await admin.DeleteAsync($"/api/admin/users/{memberId}/roles/{role}");
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, role);
        }

        // The Lecturer marker is untouched (Lecturer itself IS revocable since D106: see AdminLecturerRoleTests).
        (await QueryAsync(db => db.UserRoles.AsNoTracking().SingleAsync(r => r.UserId == memberId))).ValidUntil.ShouldBeNull();
    }

    [DbFact]
    public async Task A_system_admin_cannot_remove_their_own_last_system_admin_role()
    {
        var (admin, adminId) = await NewAdminAsync();
        using var adminClient = admin;

        using var response = await adminClient.DeleteAsync($"/api/admin/users/{adminId}/roles/SystemAdmin");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ApiClient.ReadAsync(response)).GetProperty("code").GetString().ShouldBe("role.last_system_admin");
        (await QueryAsync(db => db.UserRoles.AsNoTracking().SingleAsync(r => r.UserId == adminId))).ValidUntil.ShouldBeNull();
        (await adminClient.GetAsync("/api/admin/users")).StatusCode.ShouldBe(HttpStatusCode.OK); // still an admin, still signed in
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.RoleRevoke))).ShouldBe(0);
    }

    [DbFact]
    public async Task The_system_never_ends_with_zero_active_system_admins()
    {
        var (admin, adminId) = await NewAdminAsync();
        using var adminClient = admin;
        var inactiveSpare = await TestAccounts.CreateAsync(Factory, "spare@example.edu", null, "Spare Admin", active: false, roles: RoleNames.SystemAdmin);

        // Two holders exist, but only one is ACTIVE: the active one cannot go.
        using var self = await adminClient.DeleteAsync($"/api/admin/users/{adminId}/roles/SystemAdmin");
        self.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        // Removing the INACTIVE holder's role changes nothing for the rule, so it is fine.
        using var spare = await adminClient.DeleteAsync($"/api/admin/users/{inactiveSpare}/roles/SystemAdmin");
        spare.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await RoleRowCountAsync(adminId)).ShouldBe(1);
    }

    [DbFact]
    public async Task With_two_active_system_admins_one_may_remove_the_other_but_then_the_last_is_protected()
    {
        var (admin, adminId) = await NewAdminAsync();
        using var adminClient = admin;
        var (second, secondId) = await NewUserLoggedInAsync("second.admin@example.edu", RoleNames.SystemAdmin);
        using var secondClient = second;

        using var removeSecond = await adminClient.DeleteAsync($"/api/admin/users/{secondId}/roles/SystemAdmin");
        removeSecond.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await secondClient.GetAsync("/api/admin/users")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized); // their session ended

        using var removeSelf = await adminClient.DeleteAsync($"/api/admin/users/{adminId}/roles/SystemAdmin");
        removeSelf.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [DbFact]
    public async Task A_system_admin_may_step_down_when_another_active_system_admin_exists()
    {
        var (admin, adminId) = await NewAdminAsync();
        using var adminClient = admin;
        await TestAccounts.CreateAsync(Factory, "second.admin@example.edu", TestAccounts.StrongPassword, "Second Admin", true, RoleNames.SystemAdmin);

        using var response = await adminClient.DeleteAsync($"/api/admin/users/{adminId}/roles/SystemAdmin");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await adminClient.GetAsync("/api/admin/users")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized); // own sessions end too
    }

    [DbFact]
    public async Task Two_admins_removing_each_other_at_once_cannot_leave_zero_admins()
    {
        var (first, firstId) = await NewAdminAsync("first.admin@example.edu");
        using var firstClient = first;
        var (second, secondId) = await NewUserLoggedInAsync("second.admin@example.edu", RoleNames.SystemAdmin);
        using var secondClient = second;

        var results = await Task.WhenAll(
            firstClient.DeleteAsync($"/api/admin/users/{secondId}/roles/SystemAdmin"),
            secondClient.DeleteAsync($"/api/admin/users/{firstId}/roles/SystemAdmin"));

        results.Count(r => r.StatusCode == HttpStatusCode.NoContent).ShouldBe(1);
        results.Count(r => r.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.Unauthorized).ShouldBe(1);
        var stillValid = await QueryAsync(db => db.UserRoles.AsNoTracking().Where(r => r.ValidUntil == null).CountAsync());
        stillValid.ShouldBe(1);
    }
}
