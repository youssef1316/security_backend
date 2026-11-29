using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Admin;

/// <summary>
/// <c>DELETE /api/admin/users/{id}</c> (soft delete, D107): ends every role, revokes every session, renews the stamp and keeps
/// the email and university id taken forever. Refused for yourself, for the last active System Admin and for a director of an
/// offering that has not ended.
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class AdminDeleteUserTests(TestDatabaseFixture database) : AdminLifecycleTestBase(database)
{
    [DbFact]
    public async Task Deleting_an_account_soft_deletes_it_ends_every_role_and_session_and_keeps_the_email_and_university_id()
    {
        var (admin, adminId) = await NewUniqueAdminAsync();
        using var _ = admin;
        var departmentId = await NewDepartmentAsync();
        var (director, directorId) = await NewDirectorInAsync(departmentId);
        using var __ = director;
        var (_, offering) = await NewOfferingAsync(director);

        // A person with a global Lecturer marker, a global TA marker, a course-scope TA row and a live session.
        var email = UniqueEmail("leaver");
        var universityId = $"U{Guid.NewGuid():N}"[..12];
        var (personClient, personId) = await NewUserLoggedInAsync(email, RoleNames.Lecturer, RoleNames.TA);
        using var ___ = personClient;
        await SetUniversityIdAsync(personId, universityId);
        await AddCourseRoleAsync(personId, RoleNames.TA, offering, directorId);
        (await personClient.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var stampBefore = await SecurityStampOfAsync(personId);
        Factory.Clock.Advance(TimeSpan.FromSeconds(5));

        using var response = await admin.DeleteAsync($"/api/admin/users/{personId}");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // The row is soft-deleted and inactive; email and university id are NOT changed.
        var user = await UserIncludingDeletedAsync(personId);
        user.DeletedAt.ShouldNotBeNull();
        user.IsActive.ShouldBeFalse();
        user.Email.ShouldBe(email);
        user.UniversityId.ShouldBe(universityId);
        (await SecurityStampOfAsync(personId)).ShouldNotBe(stampBefore);

        // Every role row ended (global and course scope); the rows stay for history.
        var rows = await RoleRowsAsync(personId);
        rows.Count.ShouldBe(3);
        rows.ShouldAllBe(r => !r.IsValidAt(Factory.Clock.UtcNow));

        // Sessions are revoked: the old cookie is dead and the account cannot sign in again.
        (await personClient.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await QueryAsync(db => db.UserSessions.CountAsync(s => s.UserId == personId && s.RevokedAt == null))).ShouldBe(0);
        using var again = NewClient();
        (await again.LoginAsync(email, TestAccounts.StrongPassword)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        // Hidden from the list, never reusable: creating the same email / university id is a 409.
        var list = await ApiClient.ReadAsync(await admin.GetAsync($"/api/admin/users?q={Uri.EscapeDataString(email)}"));
        list.GetProperty("items").GetArrayLength().ShouldBe(0);
        using var sameEmail = await admin.PostAsync("/api/admin/users", new { email, fullName = "Second Person" });
        sameEmail.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ApiClient.ReadAsync(sameEmail)).GetProperty("code").GetString().ShouldBe("user.email_taken");
        using var sameUniversityId = await admin.PostAsync("/api/admin/users", new { email = UniqueEmail("other"), fullName = "Third Person", universityId });
        sameUniversityId.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ApiClient.ReadAsync(sameUniversityId)).GetProperty("code").GetString().ShouldBe("user.university_id_taken");

        // Audit: user.delete (actor, target, the roles that ended; no email) and the session revocation.
        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.UserDelete && a.EntityId == personId.ToString()));
        audit.UserId.ShouldBe(adminId);
        audit.EntityType.ShouldBe("user");
        using var oldValues = JsonDocument.Parse(audit.OldValues!);
        StringsOf(oldValues, "roles").Order().ShouldBe(new[] { RoleNames.Lecturer, RoleNames.TA, $"{RoleNames.TA}@{offering}" }.Order());
        audit.OldValues!.ShouldNotContain(email);
        audit.NewValues!.ShouldNotContain(email);
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.SessionRevoke && a.EntityId == personId.ToString()))).ShouldBe(1);
    }

    [DbFact]
    public async Task Only_a_system_admin_with_a_csrf_token_can_delete_and_nothing_changes_otherwise()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;
        var victim = await TestAccounts.CreateAsync(Factory, UniqueEmail("victim"), TestAccounts.StrongPassword, "Vic Tim", true, RoleNames.Student);

        using var anonymous = NewClient();
        (await anonymous.SendAsync(HttpMethod.Delete, $"/api/admin/users/{victim}", null, withCsrf: false)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        foreach (var role in new[] { RoleNames.Student, RoleNames.TA, RoleNames.Lecturer, RoleNames.CourseDirector, RoleNames.StudentsAdmin })
        {
            using var client = (await NewUserLoggedInAsync(UniqueEmail(role.ToLowerInvariant()), role)).Client;
            (await client.DeleteAsync($"/api/admin/users/{victim}")).StatusCode.ShouldBe(HttpStatusCode.Forbidden, role);
        }

        (await admin.SendAsync(HttpMethod.Delete, $"/api/admin/users/{victim}", null, withCsrf: false)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        (await UserIncludingDeletedAsync(victim)).DeletedAt.ShouldBeNull();
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.UserDelete && a.EntityId == victim.ToString()))).ShouldBe(0);
    }

    [DbFact]
    public async Task Deleting_a_student_keeps_the_enrolment_rows()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;
        var departmentId = await NewDepartmentAsync();
        var (director, _) = await NewDirectorInAsync(departmentId);
        using var ___ = director;
        var (_, offering) = await NewOfferingAsync(director);
        var studentId = await TestAccounts.CreateAsync(Factory, UniqueEmail("student"), TestAccounts.StrongPassword, "Stu Dent", true, RoleNames.Student);
        await AddEnrolmentAsync(studentId, offering);

        (await admin.DeleteAsync($"/api/admin/users/{studentId}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // The enrolment is history (grades hang on it): nothing is deleted, the row still points to the hidden user.
        (await QueryAsync(db => db.Enrolments.CountAsync(e => e.StudentId == studentId && e.OfferingId == offering))).ShouldBe(1);
        (await UserIncludingDeletedAsync(studentId)).DeletedAt.ShouldNotBeNull();
    }

    [DbFact]
    public async Task An_unknown_or_already_deleted_account_is_404_user_not_found()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;
        var victim = await TestAccounts.CreateAsync(Factory, UniqueEmail("victim"), TestAccounts.StrongPassword, "Vic Tim", true, RoleNames.Student);

        using var unknown = await admin.DeleteAsync($"/api/admin/users/{Guid.NewGuid()}");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ApiClient.ReadAsync(unknown)).GetProperty("code").GetString().ShouldBe("user.not_found");

        (await admin.DeleteAsync($"/api/admin/users/{victim}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var twice = await admin.DeleteAsync($"/api/admin/users/{victim}");
        twice.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ApiClient.ReadAsync(twice)).GetProperty("code").GetString().ShouldBe("user.not_found");
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.UserDelete && a.EntityId == victim.ToString()))).ShouldBe(1);
    }

    [DbFact]
    public async Task Deleting_yourself_is_409_user_delete_self_and_changes_nothing()
    {
        var (admin, adminId) = await NewUniqueAdminAsync();
        using var __ = admin;

        using var response = await admin.DeleteAsync($"/api/admin/users/{adminId}");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ApiClient.ReadAsync(response)).GetProperty("code").GetString().ShouldBe("user.delete_self");
        (await UserIncludingDeletedAsync(adminId)).DeletedAt.ShouldBeNull();
        (await admin.GetAsync("/api/admin/users")).StatusCode.ShouldBe(HttpStatusCode.OK); // still signed in
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.UserDelete && a.EntityId == adminId.ToString()))).ShouldBe(0);
    }

    [DbFact]
    public async Task A_director_of_an_active_offering_cannot_be_deleted_until_the_offering_is_handed_over()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;
        var departmentId = await NewDepartmentAsync();
        var (oldDirector, oldDirectorId) = await NewDirectorInAsync(departmentId);
        using var ___ = oldDirector;
        var (_, active) = await NewOfferingAsync(oldDirector, ActiveYear, "Semester 1");
        Factory.Clock.Advance(TimeSpan.FromSeconds(5));

        using var refused = await admin.DeleteAsync($"/api/admin/users/{oldDirectorId}");

        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ApiClient.ReadAsync(refused)).GetProperty("code").GetString().ShouldBe("user.directs_active_offerings");
        (await UserIncludingDeletedAsync(oldDirectorId)).DeletedAt.ShouldBeNull();
        (await RoleRowsAsync(oldDirectorId)).ShouldAllBe(r => r.IsValidAt(Factory.Clock.UtcNow)); // no role ended
        (await oldDirector.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.OK);            // session untouched
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.UserDelete && a.EntityId == oldDirectorId.ToString()))).ShouldBe(0);

        // Hand over by creating the department's new director (D103 at creation), then the delete works.
        using var handover = await admin.PostAsync("/api/admin/users",
            new { email = UniqueEmail("successor"), fullName = "Succ Essor", role = "CourseDirector", departmentId });
        handover.StatusCode.ShouldBe(HttpStatusCode.Created, await handover.Content.ReadAsStringAsync());
        Factory.Clock.Advance(TimeSpan.FromSeconds(5));
        (await DirectorOfAsync(active)).ShouldNotBe(oldDirectorId);

        (await admin.DeleteAsync($"/api/admin/users/{oldDirectorId}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await UserIncludingDeletedAsync(oldDirectorId)).DeletedAt.ShouldNotBeNull();
    }

    [DbFact]
    public async Task A_director_whose_offerings_have_all_ended_or_whose_course_is_deleted_can_be_deleted()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;
        var departmentId = await NewDepartmentAsync();
        var (director, directorId) = await NewDirectorInAsync(departmentId);
        using var ___ = director;
        await NewOfferingAsync(director, EndedYear, "Semester 1");
        var (deletedCourse, _) = await NewOfferingAsync(director, ActiveYear, "Semester 1");
        await QueryAsync(async db =>
        {
            var course = await db.Courses.SingleAsync(c => c.Id == deletedCourse);
            course.MarkDeleted(Factory.Clock.UtcNow);
            await db.SaveChangesAsync();
            return 0;
        });
        Factory.Clock.Advance(TimeSpan.FromSeconds(5));

        using var response = await admin.DeleteAsync($"/api/admin/users/{directorId}");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync());
        (await RoleRowsAsync(directorId)).ShouldAllBe(r => !r.IsValidAt(Factory.Clock.UtcNow));
        // The ended offering still names the deleted account as its director (history); nothing was rewritten.
        (await QueryAsync(db => db.CourseOfferings.CountAsync(o => o.CourseDirectorId == directorId))).ShouldBe(2);
    }

    [DbFact]
    public async Task A_deactivated_account_can_be_deleted_and_a_system_admin_can_delete_another_system_admin()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;
        var inactive = await TestAccounts.CreateAsync(Factory, UniqueEmail("inactive"), null, "In Active", active: false, roles: RoleNames.Student);
        var secondAdmin = await TestAccounts.CreateAsync(Factory, UniqueEmail("second.admin"), TestAccounts.StrongPassword, "Second Admin", true, RoleNames.SystemAdmin);

        (await admin.DeleteAsync($"/api/admin/users/{inactive}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await admin.DeleteAsync($"/api/admin/users/{secondAdmin}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await UserIncludingDeletedAsync(inactive)).DeletedAt.ShouldNotBeNull();
        (await UserIncludingDeletedAsync(secondAdmin)).DeletedAt.ShouldNotBeNull();
    }

    // The actor of a delete is always an active System Admin other than the target, so "the last active System Admin" can
    // only happen when two admins delete each other at the same moment. The shared lock serialises them: when no other
    // active System Admin exists, at most one wins. The database is shared and never emptied (D25), so if leftover active
    // System Admins exist both deletes are legitimately allowed and the test says so instead of failing.
    [DbFact]
    public async Task Two_admins_deleting_each_other_at_once_cannot_leave_zero_active_admins()
    {
        var (first, firstId) = await NewUniqueAdminAsync();
        using var _ = first;
        var (second, secondId) = await NewUserLoggedInAsync(UniqueEmail("second.admin"), RoleNames.SystemAdmin);
        using var __ = second;
        var now = Factory.Clock.UtcNow;
        var others = await QueryAsync(async db => await (
            from userRole in db.UserRoles
            join role in db.Roles on userRole.RoleId equals role.Id
            join user in db.Users on userRole.UserId equals user.Id
            where role.Name == RoleNames.SystemAdmin && user.IsActive && userRole.ValidFrom <= now
                  && (userRole.ValidUntil == null || userRole.ValidUntil > now) && user.Id != firstId && user.Id != secondId
            select user.Id).CountAsync());

        var results = await Task.WhenAll(
            first.DeleteAsync($"/api/admin/users/{secondId}"),
            second.DeleteAsync($"/api/admin/users/{firstId}"));

        var succeeded = results.Count(r => r.StatusCode == HttpStatusCode.NoContent);
        var codes = string.Join(", ", results.Select(r => (int)r.StatusCode));
        if (others == 0)
        {
            succeeded.ShouldBe(1, codes);
        }
        else
        {
            succeeded.ShouldBeInRange(1, 2, $"{others} other active System Admins exist in the shared database: {codes}");
        }

        var deleted = await QueryAsync(db => db.Users.IgnoreQueryFilters().CountAsync(u => (u.Id == firstId || u.Id == secondId) && u.DeletedAt != null));
        deleted.ShouldBe(succeeded);
    }

    private async Task SetUniversityIdAsync(Guid userId, string universityId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        user.UpdateProfile(user.FullName, universityId, user.DepartmentId);
        await db.SaveChangesAsync();
    }

    private async Task AddEnrolmentAsync(Guid studentId, Guid offeringId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Enrolments.Add(Enrolment.Enrol(studentId, offeringId, studentId, Factory.Clock.UtcNow));
        await db.SaveChangesAsync();
    }
}
