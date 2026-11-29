using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Admin;

/// <summary>
/// Lecturer is assignable and revocable through the role routes (global marker, no department), revoking it also ends the
/// person's course-scope Lecturer rows, and assigning ANY role renews the security stamp without ending sessions (D106).
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class AdminLecturerRoleTests(TestDatabaseFixture database) : AdminLifecycleTestBase(database)
{
    private async Task<(Guid Id, string Email)> NewPersonAsync(params string[] roles)
    {
        var email = UniqueEmail("person");
        return (await TestAccounts.CreateAsync(Factory, email, TestAccounts.StrongPassword, "Pat Person", true, roles), email);
    }

    [DbFact]
    public async Task A_system_admin_can_assign_lecturer_as_a_global_marker_and_audits_it()
    {
        var (admin, adminId) = await NewUniqueAdminAsync();
        using var _ = admin;
        var (memberId, _) = await NewPersonAsync(RoleNames.Student);

        using var response = await admin.PostAsync($"/api/admin/users/{memberId}/roles", new { role = "Lecturer" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await ApiClient.ReadAsync(response)).GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("role").GetString()!).Order()
            .ShouldBe(new[] { RoleNames.Lecturer, RoleNames.Student }.Order());
        var row = (await RoleRowsAsync(memberId)).Single(r => r.ScopeId == Guid.Empty && r.ValidUntil == null && r.AssignedBy == adminId);
        row.AssignedBy.ShouldBe(adminId);

        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.RoleAssign && a.EntityId == memberId.ToString()));
        using var newValues = JsonDocument.Parse(audit.NewValues!);
        StringsOf(newValues, "globalRoles").ShouldContain(RoleNames.Lecturer);

        // Giving it twice is the same 409 as for the other roles.
        using var twice = await admin.PostAsync($"/api/admin/users/{memberId}/roles", new { role = "Lecturer" });
        twice.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [DbFact]
    public async Task Lecturer_takes_no_department_and_ta_or_student_stay_refused()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;
        var (memberId, _) = await NewPersonAsync();
        var departmentId = await NewDepartmentAsync();

        using var withDepartment = await admin.PostAsync($"/api/admin/users/{memberId}/roles", new { role = "Lecturer", departmentId });
        withDepartment.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ApiClient.ReadAsync(withDepartment)).GetProperty("errors").TryGetProperty("departmentId", out _).ShouldBeTrue();

        foreach (var role in new string?[] { "TA", "Student", "Wizard", "lecturer", "", null })
        {
            using var response = await admin.PostAsync($"/api/admin/users/{memberId}/roles", new { role });
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, $"role={role ?? "null"}");
            (await ApiClient.ReadAsync(response)).GetProperty("errors").TryGetProperty("role", out _).ShouldBeTrue($"role={role ?? "null"}");
        }

        (await RoleRowsAsync(memberId)).ShouldBeEmpty(); // nothing was written
    }

    [DbFact]
    public async Task Revoking_lecturer_ends_the_marker_and_the_course_scope_lecturer_rows_and_audits_the_offerings()
    {
        var (admin, adminId) = await NewUniqueAdminAsync();
        using var _ = admin;
        var departmentId = await NewDepartmentAsync();
        var (director, directorId) = await NewDirectorInAsync(departmentId);
        using var __ = director;
        var (_, offering) = await NewOfferingAsync(director);
        var (_, otherOffering) = await NewOfferingAsync(director, ActiveYear, "Semester 2");
        var (memberId, _) = await NewPersonAsync(RoleNames.Lecturer);
        await AddCourseRoleAsync(memberId, RoleNames.Lecturer, offering, directorId);
        await AddCourseRoleAsync(memberId, RoleNames.Lecturer, otherOffering, directorId);
        Factory.Clock.Advance(TimeSpan.FromSeconds(5));

        using var response = await admin.DeleteAsync($"/api/admin/users/{memberId}/roles/Lecturer");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var rows = await RoleRowsAsync(memberId);
        rows.Count.ShouldBe(3); // the rows stay for history
        rows.ShouldAllBe(r => !r.IsValidAt(Factory.Clock.UtcNow));

        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.RoleRevoke && a.EntityId == memberId.ToString()));
        audit.UserId.ShouldBe(adminId);
        using var oldValues = JsonDocument.Parse(audit.OldValues!);
        using var newValues = JsonDocument.Parse(audit.NewValues!);
        StringsOf(oldValues, "lecturerOfferings").Order().ShouldBe(new[] { offering.ToString(), otherOffering.ToString() }.Order());
        StringsOf(oldValues, "globalRoles").ShouldContain(RoleNames.Lecturer);
        newValues.RootElement.GetProperty("lecturerOfferings").GetArrayLength().ShouldBe(0);
    }

    [DbFact]
    public async Task Revoking_lecturer_leaves_a_course_scope_ta_row_alone()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;
        var departmentId = await NewDepartmentAsync();
        var (director, directorId) = await NewDirectorInAsync(departmentId);
        using var ___ = director;
        var (_, offering) = await NewOfferingAsync(director);
        var (memberId, _) = await NewPersonAsync(RoleNames.Lecturer, RoleNames.TA);
        await AddCourseRoleAsync(memberId, RoleNames.TA, offering, directorId);
        Factory.Clock.Advance(TimeSpan.FromSeconds(5));

        (await admin.DeleteAsync($"/api/admin/users/{memberId}/roles/Lecturer")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var taRoleId = await QueryAsync(db => db.Roles.Where(r => r.Name == RoleNames.TA).Select(r => r.Id).SingleAsync());
        var rows = await RoleRowsAsync(memberId);
        rows.Where(r => r.RoleId == taRoleId).ShouldAllBe(r => r.IsValidAt(Factory.Clock.UtcNow)); // global TA marker and the TA course row
    }

    [DbFact]
    public async Task Revoking_a_role_the_user_does_not_hold_is_404_and_ta_or_student_stay_400_for_revoke()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;
        var (memberId, _) = await NewPersonAsync(RoleNames.Student);

        using var notHeld = await admin.DeleteAsync($"/api/admin/users/{memberId}/roles/Lecturer");
        notHeld.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ApiClient.ReadAsync(notHeld)).GetProperty("code").GetString().ShouldBe("role.not_assigned");

        foreach (var role in new[] { "TA", "Student", "Wizard" })
        {
            using var response = await admin.DeleteAsync($"/api/admin/users/{memberId}/roles/{role}");
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, role);
        }
    }

    // ---------- security stamp on grant (D106) ----------

    [DbFact]
    public async Task Assigning_a_role_renews_the_security_stamp_but_does_not_end_the_sessions()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;
        var (memberClient, memberId) = await NewUserLoggedInAsync(UniqueEmail("member"), RoleNames.Student);
        using var ___ = memberClient;
        var stampBefore = await SecurityStampOfAsync(memberId);

        using var response = await admin.PostAsync($"/api/admin/users/{memberId}/roles", new { role = "Lecturer" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await SecurityStampOfAsync(memberId)).ShouldNotBe(stampBefore);
        (await QueryAsync(db => db.UserSessions.CountAsync(s => s.UserId == memberId && s.RevokedAt == null))).ShouldBe(1); // not revoked
        (await memberClient.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.OK); // same session still works
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.SessionRevoke && a.EntityId == memberId.ToString()))).ShouldBe(0);
    }

    [DbFact]
    public async Task Every_assignable_role_renews_the_security_stamp_and_a_refused_assignment_does_not()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;
        var departmentId = await NewDepartmentAsync();
        var (memberId, _) = await NewPersonAsync(RoleNames.Student);

        var seen = new HashSet<string?> { await SecurityStampOfAsync(memberId) };
        (await admin.PostAsync($"/api/admin/users/{memberId}/roles", new { role = "StudentsAdmin" })).StatusCode.ShouldBe(HttpStatusCode.OK);
        seen.Add(await SecurityStampOfAsync(memberId)).ShouldBeTrue("StudentsAdmin");
        (await admin.PostAsync($"/api/admin/users/{memberId}/roles", new { role = "CourseDirector", departmentId })).StatusCode.ShouldBe(HttpStatusCode.OK);
        seen.Add(await SecurityStampOfAsync(memberId)).ShouldBeTrue("CourseDirector");

        var afterGrants = await SecurityStampOfAsync(memberId);
        (await admin.PostAsync($"/api/admin/users/{memberId}/roles", new { role = "CourseDirector", departmentId })).StatusCode.ShouldBe(HttpStatusCode.Conflict); // already held
        (await admin.PostAsync($"/api/admin/users/{memberId}/roles", new { role = "TA" })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await SecurityStampOfAsync(memberId)).ShouldBe(afterGrants);
    }
}
