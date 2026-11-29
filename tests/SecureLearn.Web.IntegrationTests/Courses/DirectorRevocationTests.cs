using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Enums;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Courses;

/// <summary>
/// The S6 amendment (D54): taking the global CourseDirector role away, or deactivating the account, also ends every
/// course-scope CourseDirector row, so the former director is no longer linked to the offerings they ran (fail closed).
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class DirectorRevocationTests(TestDatabaseFixture database) : CourseTestBase(database)
{
    private sealed record World(ApiClient Admin, Guid AdminId, Guid DirectorId, Guid OfferingOne, Guid OfferingTwo, Guid OtherDirectorId, Guid OtherOffering)
        : IDisposable
    {
        public ApiClient? Director { get; init; }

        public void Dispose()
        {
            Admin.Dispose();
            Director?.Dispose();
        }
    }

    // A System Admin, a director with two offerings (signed in), and a second director with one.
    private async Task<World> BuildAsync()
    {
        var (admin, adminId) = await NewAdminAsync();
        var (director, directorId) = await NewDirectorAsync();
        var course = await CreateCourseAsync(director, "CS101");
        var one = await CreateOfferingAsync(director, course, "2025/26", "Semester 1");
        var two = await CreateOfferingAsync(director, course, "2025/26", "Semester 2");

        var (other, otherId) = await NewDirectorAsync("director.two@example.edu");
        using var otherClient = other;
        var otherCourse = await CreateCourseAsync(otherClient, "CS202");
        var otherOffering = await CreateOfferingAsync(otherClient, otherCourse);

        return new World(admin, adminId, directorId, one, two, otherId, otherOffering) { Director = director };
    }

    [DbFact]
    public async Task Revoking_the_global_director_role_ends_all_their_course_rows_logs_them_out_and_unlinks_them()
    {
        using var world = await BuildAsync();
        (await AccessAsync(world.DirectorId, world.OfferingOne, CourseAction.AssignStaff)).ShouldBe(CourseAccessDecision.Allowed);
        (await AccessAsync(world.DirectorId, world.OfferingTwo, CourseAction.AssignStaff)).ShouldBe(CourseAccessDecision.Allowed);

        Factory.Clock.Advance(TimeSpan.FromSeconds(5));
        using var revoke = await world.Admin.DeleteAsync($"/api/admin/users/{world.DirectorId}/roles/CourseDirector");

        revoke.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var now = Factory.Clock.UtcNow;
        foreach (var offering in new[] { world.OfferingOne, world.OfferingTwo })
        {
            var row = await CourseRoleRowAsync(world.DirectorId, RoleNames.CourseDirector, offering); // rows stay
            row.IsValidAt(now).ShouldBeFalse();
            row.ValidUntil.ShouldBe(now);
            (await AccessAsync(world.DirectorId, offering, CourseAction.AssignStaff)).ShouldBe(CourseAccessDecision.NotLinked); // 404
        }

        // course_director_id still names them (history), but without the row there is no link.
        (await QueryAsync(db => db.CourseOfferings.AsNoTracking().CountAsync(o => o.CourseDirectorId == world.DirectorId))).ShouldBe(2);

        // The other director is untouched.
        (await AccessAsync(world.OtherDirectorId, world.OtherOffering, CourseAction.AssignStaff)).ShouldBe(CourseAccessDecision.Allowed);

        // Sessions ended in the same step.
        (await world.Director!.GetAsync($"/api/offerings/{world.OfferingOne}/staff")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        // One audit row for the revoke, naming the offerings whose link ended.
        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.RoleRevoke));
        audit.UserId.ShouldBe(world.AdminId);
        var old = JsonDocument.Parse(audit.OldValues!).RootElement.GetProperty("courseDirectorOfferings").EnumerateArray().Select(e => e.GetString()).ToList();
        old.Order().ShouldBe(new[] { world.OfferingOne.ToString(), world.OfferingTwo.ToString() }.Order());
        JsonDocument.Parse(audit.NewValues!).RootElement.GetProperty("courseDirectorOfferings").GetArrayLength().ShouldBe(0);
    }

    [DbFact]
    public async Task A_director_whose_global_role_was_removed_and_given_back_gets_404_on_their_old_offerings()
    {
        using var world = await BuildAsync();
        Factory.Clock.Advance(TimeSpan.FromSeconds(5));
        (await world.Admin.DeleteAsync($"/api/admin/users/{world.DirectorId}/roles/CourseDirector")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        // While the global role is gone, the coarse gate answers 403 for a fresh login.
        using var during = NewClient();
        (await during.LoginAsync(DirectorEmail, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        (await during.GetAsync($"/api/offerings/{world.OfferingOne}/staff")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // Giving the global role back does NOT bring the offerings back by itself: the link stays cut (fail closed). The
        // role now needs a department (D103) and hands over only the department's ACTIVE offerings; these two (2025/26) have
        // ended, so nothing comes back. (Active ones do: see AdminRoleHandoverTests.)
        (await world.Admin.PostAsync($"/api/admin/users/{world.DirectorId}/roles", new { role = "CourseDirector", departmentId = DepartmentId })).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var after = NewClient();
        (await after.LoginAsync(DirectorEmail, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        (await after.GetAsync($"/api/offerings/{world.OfferingOne}/staff")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await after.PostAsync($"/api/offerings/{world.OfferingTwo}/staff", new { userId = Guid.NewGuid(), role = "TA" })).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var list = await BodyAsync(await after.GetAsync("/api/director/offerings"));
        list.GetProperty("totalCount").GetInt32().ShouldBe(0);
    }

    [DbFact]
    public async Task Revoking_any_other_privileged_role_leaves_the_directors_course_rows_alone()
    {
        using var world = await BuildAsync();
        (await world.Admin.PostAsync($"/api/admin/users/{world.DirectorId}/roles", new { role = "StudentsAdmin" })).StatusCode.ShouldBe(HttpStatusCode.OK);
        Factory.Clock.Advance(TimeSpan.FromSeconds(5));

        (await world.Admin.DeleteAsync($"/api/admin/users/{world.DirectorId}/roles/StudentsAdmin")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await AccessAsync(world.DirectorId, world.OfferingOne, CourseAction.AssignStaff)).ShouldBe(CourseAccessDecision.Allowed);
        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.RoleRevoke));
        audit.OldValues!.ShouldNotContain("courseDirectorOfferings");
    }

    [DbFact]
    public async Task Deactivating_a_director_ends_their_course_rows_too_and_reactivating_does_not_bring_them_back()
    {
        using var world = await BuildAsync();
        Factory.Clock.Advance(TimeSpan.FromSeconds(5));

        using var deactivate = await world.Admin.SendAsync(HttpMethod.Patch, $"/api/admin/users/{world.DirectorId}", new { isActive = false });

        deactivate.StatusCode.ShouldBe(HttpStatusCode.OK);
        var now = Factory.Clock.UtcNow;
        foreach (var offering in new[] { world.OfferingOne, world.OfferingTwo })
        {
            (await CourseRoleRowAsync(world.DirectorId, RoleNames.CourseDirector, offering)).IsValidAt(now).ShouldBeFalse();
        }

        (await AccessAsync(world.OtherDirectorId, world.OtherOffering, CourseAction.AssignStaff)).ShouldBe(CourseAccessDecision.Allowed);
        var audits = await QueryAsync(db => db.AuditLogs.AsNoTracking().Where(a => a.Action == AuditActions.RoleRevoke).ToListAsync());
        var revoke = audits.Single();
        JsonDocument.Parse(revoke.OldValues!).RootElement.GetProperty("courseDirectorOfferings").GetArrayLength().ShouldBe(2);
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.UserDeactivate))).ShouldBe(1);

        // Reactivation restores the account, not the links (a new decision for each offering, fail closed).
        (await world.Admin.SendAsync(HttpMethod.Patch, $"/api/admin/users/{world.DirectorId}", new { isActive = true })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await AccessAsync(world.DirectorId, world.OfferingOne, CourseAction.AssignStaff)).ShouldBe(CourseAccessDecision.NotLinked);
    }

    [DbFact]
    public async Task Deactivating_a_user_with_no_director_rows_writes_no_extra_audit_row()
    {
        using var world = await BuildAsync();
        var plain = await NewStaffCandidateAsync("plain@example.edu", RoleNames.TA);

        (await world.Admin.SendAsync(HttpMethod.Patch, $"/api/admin/users/{plain}", new { isActive = false })).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.RoleRevoke))).ShouldBe(0);
    }
}
