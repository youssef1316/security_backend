using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Courses;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Admin;

/// <summary>
/// D103, the Course Director handover: <c>POST /api/admin/users/{id}/roles</c> with CourseDirector needs a department,
/// moves the user into it and gives them every ACTIVE offering of that department (course not deleted, end date today or
/// later). The previous director's link ends; ended offerings, other departments and deleted courses are left alone.
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class AdminRoleHandoverTests(TestDatabaseFixture database) : CourseTestBase(database)
{
    // Offering dates come from the semester, so these years are far enough in the past / future to be stable.
    private const string ActiveYear = "2090/91";
    private const string EndedYear = "2001/02";
    private const string NewDirectorEmail = "new.director@example.edu";

    private sealed record World(
        ApiClient Admin, Guid AdminId, ApiClient OldDirector, Guid OldDirectorId, Guid NewPersonId,
        Guid ActiveOne, Guid ActiveTwo, Guid Ended, Guid OtherDepartmentOffering, Guid DeletedCourseOffering) : IDisposable
    {
        public void Dispose()
        {
            Admin.Dispose();
            OldDirector.Dispose();
        }
    }

    // A System Admin; an old director of department CS with two active offerings, one ended offering and one active
    // offering of a course that is then deleted; a director of another department with an active offering; and a person
    // (Lecturer marker, no department yet) who is about to become a Course Director.
    private async Task<World> BuildAsync()
    {
        var (admin, adminId) = await NewAdminAsync();
        var (oldDirector, oldDirectorId) = await NewDirectorAsync();

        var course = await CreateCourseAsync(oldDirector, "CS101");
        var activeOne = await CreateOfferingAsync(oldDirector, course, ActiveYear, "Semester 1");
        var activeTwo = await CreateOfferingAsync(oldDirector, course, ActiveYear, "Semester 2");
        var ended = await CreateOfferingAsync(oldDirector, course, EndedYear, "Semester 1");

        var deletedCourse = await CreateCourseAsync(oldDirector, "CS999");
        var deletedCourseOffering = await CreateOfferingAsync(oldDirector, deletedCourse, ActiveYear, "Semester 1");
        await QueryAsync(async db =>
        {
            var tracked = await db.Courses.SingleAsync(c => c.Id == deletedCourse);
            tracked.MarkDeleted(Factory.Clock.UtcNow);
            await db.SaveChangesAsync();
            return 0;
        });

        var otherDepartment = await SeedDepartmentAsync("MA", "Mathematics");
        var (other, otherId) = await NewDirectorAsync("director.maths@example.edu", withDepartment: false);
        using (other)
        {
            await SetDepartmentAsync(otherId, otherDepartment);
            var otherCourse = await CreateCourseAsync(other, "MA101");
            var otherOffering = await CreateOfferingAsync(other, otherCourse, ActiveYear, "Semester 1");

            var newPersonId = await TestAccounts.CreateAsync(
                Factory, NewDirectorEmail, TestAccounts.StrongPassword, "Nadia Director", true, RoleNames.Lecturer);

            // The fake clock does not move by itself: later "valid_until = now" must be after "valid_from".
            Factory.Clock.Advance(TimeSpan.FromSeconds(5));
            return new World(admin, adminId, oldDirector, oldDirectorId, newPersonId, activeOne, activeTwo, ended, otherOffering, deletedCourseOffering);
        }
    }

    private async Task<Guid> SeedDepartmentAsync(string code, string name)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var department = Department.Create(code, name, "Science", Factory.Clock.UtcNow);
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        return department.Id;
    }

    private Task<HttpResponseMessage> AssignDirectorAsync(World world, Guid? departmentId, Guid? userId = null) =>
        world.Admin.PostAsync($"/api/admin/users/{userId ?? world.NewPersonId}/roles", new { role = "CourseDirector", departmentId });

    private static Guid[] IdsOf(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToArray();

    private async Task<Guid[]> DirectedByAsync(ApiClient client) =>
        IdsOf(await BodyAsync(await client.GetAsync("/api/director/offerings")));

    private Task<Guid> DirectorOfAsync(Guid offeringId) =>
        QueryAsync(db => db.CourseOfferings.AsNoTracking().Where(o => o.Id == offeringId).Select(o => o.CourseDirectorId).SingleAsync());

    [DbFact]
    public async Task The_new_director_gets_the_active_offerings_of_the_department_and_nothing_else()
    {
        using var world = await BuildAsync();

        using var response = await AssignDirectorAsync(world, DepartmentId);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        using var newDirector = NewClient();
        (await newDirector.LoginAsync(NewDirectorEmail, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        // The new director lists exactly the two active offerings of their department.
        (await DirectedByAsync(newDirector)).Order().ShouldBe(new[] { world.ActiveOne, world.ActiveTwo }.Order());
        (await AccessAsync(world.NewPersonId, world.ActiveOne, CourseAction.AssignStaff)).ShouldBe(CourseAccessDecision.Allowed);

        // The offerings carry the new director; the ended one, the other department's and the deleted course's do not move.
        (await DirectorOfAsync(world.ActiveOne)).ShouldBe(world.NewPersonId);
        (await DirectorOfAsync(world.ActiveTwo)).ShouldBe(world.NewPersonId);
        (await DirectorOfAsync(world.Ended)).ShouldBe(world.OldDirectorId);
        (await DirectorOfAsync(world.DeletedCourseOffering)).ShouldBe(world.OldDirectorId);
        (await DirectorOfAsync(world.OtherDepartmentOffering)).ShouldNotBe(world.NewPersonId);
        (await QueryAsync(db => db.CourseOfferings.AsNoTracking().CountAsync(o => o.CourseDirectorId == world.NewPersonId))).ShouldBe(2);

        // The profile now names the department.
        (await QueryAsync(db => db.Users.AsNoTracking().Where(u => u.Id == world.NewPersonId).Select(u => u.DepartmentId).SingleAsync()))
            .ShouldBe(DepartmentId);
        (await BodyAsync(await newDirector.GetAsync("/api/me"))).GetProperty("departmentId").GetGuid().ShouldBe(DepartmentId);
    }

    [DbFact]
    public async Task The_previous_director_loses_the_handed_over_offerings_at_once_and_keeps_the_ended_one()
    {
        using var world = await BuildAsync();
        (await DirectedByAsync(world.OldDirector)).Length.ShouldBe(3); // two active + the ended one (the deleted course is not listed)

        (await AssignDirectorAsync(world, DepartmentId)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Same session, no logout needed: access is read from the database on every request.
        (await DirectedByAsync(world.OldDirector)).ShouldBe([world.Ended]);
        (await world.OldDirector.GetAsync($"/api/offerings/{world.ActiveOne}/staff")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await world.OldDirector.GetAsync($"/api/offerings/{world.ActiveTwo}/staff")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await world.OldDirector.GetAsync($"/api/offerings/{world.Ended}/staff")).StatusCode.ShouldBe(HttpStatusCode.OK);

        // The old director's course rows: ended on the two handed over offerings, untouched on the others.
        var now = Factory.Clock.UtcNow;
        foreach (var offering in new[] { world.ActiveOne, world.ActiveTwo })
        {
            var row = await CourseRoleRowAsync(world.OldDirectorId, RoleNames.CourseDirector, offering); // rows stay for history
            row.IsValidAt(now).ShouldBeFalse();
            row.ValidUntil.ShouldNotBeNull();
        }

        (await CourseRoleRowAsync(world.OldDirectorId, RoleNames.CourseDirector, world.Ended)).IsValidAt(now).ShouldBeTrue();
        (await CourseRoleRowAsync(world.OldDirectorId, RoleNames.CourseDirector, world.DeletedCourseOffering)).IsValidAt(now).ShouldBeTrue();

        // The new director's course rows are valid and were assigned by the System Admin.
        foreach (var offering in new[] { world.ActiveOne, world.ActiveTwo })
        {
            var row = await CourseRoleRowAsync(world.NewPersonId, RoleNames.CourseDirector, offering);
            row.IsValidAt(now).ShouldBeTrue();
            row.AssignedBy.ShouldBe(world.AdminId);
        }
    }

    [DbFact]
    public async Task The_handover_is_audited_once_per_offering_and_the_department_change_is_logged()
    {
        using var world = await BuildAsync();

        (await AssignDirectorAsync(world, DepartmentId)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var changes = await QueryAsync(db => db.AuditLogs.AsNoTracking().Where(a => a.Action == AuditActions.OfferingDirectorChange).ToListAsync());
        changes.Select(a => a.EntityId).Order().ShouldBe(new[] { world.ActiveOne.ToString(), world.ActiveTwo.ToString() }.Order());
        changes.ShouldAllBe(a => a.UserId == world.AdminId && a.EntityType == "offering");
        var first = changes.Single(a => a.EntityId == world.ActiveOne.ToString());
        JsonDocument.Parse(first.OldValues!).RootElement.GetProperty("courseDirectorId").GetGuid().ShouldBe(world.OldDirectorId);
        JsonDocument.Parse(first.NewValues!).RootElement.GetProperty("courseDirectorId").GetGuid().ShouldBe(world.NewPersonId);

        var update = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.UserUpdate));
        update.EntityId.ShouldBe(world.NewPersonId.ToString());
        JsonDocument.Parse(update.NewValues!).RootElement.GetProperty("departmentId").GetGuid().ShouldBe(DepartmentId);

        var assign = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.RoleAssign && a.EntityType == "user")); // the offering.create setup also writes course-scope role.assign rows
        assign.EntityId.ShouldBe(world.NewPersonId.ToString());
        JsonDocument.Parse(assign.NewValues!).RootElement.GetProperty("handedOverOfferings").GetArrayLength().ShouldBe(2);
    }

    [DbFact]
    public async Task A_missing_or_empty_department_is_a_400_on_department_id_and_nothing_changes()
    {
        using var world = await BuildAsync();

        foreach (var departmentId in new Guid?[] { null, Guid.Empty })
        {
            using var response = await AssignDirectorAsync(world, departmentId);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await BodyAsync(response)).GetProperty("errors").TryGetProperty("departmentId", out _).ShouldBeTrue();
        }

        await NothingChangedAsync(world);
    }

    [DbFact]
    public async Task An_unknown_or_deleted_department_is_department_not_found_on_department_id()
    {
        using var world = await BuildAsync();
        var deletedDepartment = await SeedDepartmentAsync("OLD", "Closed Department");
        await QueryAsync(async db =>
        {
            var tracked = await db.Departments.SingleAsync(d => d.Id == deletedDepartment);
            tracked.MarkDeleted(Factory.Clock.UtcNow);
            await db.SaveChangesAsync();
            return 0;
        });

        foreach (var departmentId in new[] { Guid.NewGuid(), deletedDepartment })
        {
            using var response = await AssignDirectorAsync(world, departmentId);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            var body = await BodyAsync(response);
            body.GetProperty("code").GetString().ShouldBe("department.not_found");
            body.GetProperty("errors").TryGetProperty("departmentId", out _).ShouldBeTrue();
        }

        await NothingChangedAsync(world);
    }

    [DbTheory]
    [InlineData("StudentsAdmin")]
    [InlineData("SystemAdmin")]
    public async Task A_department_is_refused_for_the_other_roles(string role)
    {
        using var world = await BuildAsync();

        using var response = await world.Admin.PostAsync($"/api/admin/users/{world.NewPersonId}/roles", new { role, departmentId = DepartmentId });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await BodyAsync(response)).GetProperty("errors").TryGetProperty("departmentId", out _).ShouldBeTrue();
        await NothingChangedAsync(world);
    }

    [DbFact]
    public async Task A_student_of_one_of_the_offerings_cannot_become_director_and_nothing_changes()
    {
        using var world = await BuildAsync();
        var studentId = await TestAccounts.CreateAsync(Factory, "student.director@example.edu", TestAccounts.StrongPassword, "Sam Student", true, RoleNames.Student);
        await EnrolAsync(studentId, world.ActiveTwo);

        using var response = await AssignDirectorAsync(world, DepartmentId, studentId);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await BodyAsync(response)).GetProperty("code").GetString().ShouldBe("course_director.enrolled_student");
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.UserId == studentId && r.ScopeId == Guid.Empty))).ShouldBe(1); // the Student marker only
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.UserId == studentId && r.ScopeId != Guid.Empty))).ShouldBe(0);
        (await DirectorOfAsync(world.ActiveOne)).ShouldBe(world.OldDirectorId);
        (await DirectorOfAsync(world.ActiveTwo)).ShouldBe(world.OldDirectorId);
        (await QueryAsync(db => db.Users.AsNoTracking().Where(u => u.Id == studentId).Select(u => u.DepartmentId).SingleAsync())).ShouldBeNull();
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.OfferingDirectorChange || (a.Action == AuditActions.RoleAssign && a.EntityType == "user")))).ShouldBe(0);
        (await DirectedByAsync(world.OldDirector)).Length.ShouldBe(3);
    }

    [DbFact]
    public async Task A_student_of_an_ended_offering_or_a_withdrawn_student_is_not_blocked()
    {
        using var world = await BuildAsync();
        var pastStudent = await TestAccounts.CreateAsync(Factory, "past.student@example.edu", TestAccounts.StrongPassword, "Pat Past", true, RoleNames.Student);
        await EnrolAsync(pastStudent, world.Ended); // an ended offering is not handed over, so it does not matter
        var withdrawn = await TestAccounts.CreateAsync(Factory, "withdrawn@example.edu", TestAccounts.StrongPassword, "Wes Withdrawn", true, RoleNames.Student);
        await EnrolAsync(withdrawn, world.ActiveOne, SecureLearn.Domain.Enums.EnrolmentStatus.Withdrawn);

        (await AssignDirectorAsync(world, DepartmentId, pastStudent)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await AssignDirectorAsync(world, DepartmentId, withdrawn)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [DbFact]
    public async Task A_director_whose_role_was_revoked_gets_the_active_offerings_back_when_the_role_is_given_again()
    {
        using var world = await BuildAsync();
        (await world.Admin.DeleteAsync($"/api/admin/users/{world.OldDirectorId}/roles/CourseDirector")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        Factory.Clock.Advance(TimeSpan.FromSeconds(5));

        (await AssignDirectorAsync(world, DepartmentId, world.OldDirectorId)).StatusCode.ShouldBe(HttpStatusCode.OK);

        using var again = NewClient();
        (await again.LoginAsync(DirectorEmail, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        (await DirectedByAsync(again)).Order().ShouldBe(new[] { world.ActiveOne, world.ActiveTwo }.Order());
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.UserId == world.OldDirectorId && r.ScopeId == world.ActiveOne))).ShouldBe(1); // reinstated, not duplicated
        // The ended offering stays unlinked: the revoke cut it and the handover does not include ended offerings.
        (await AccessAsync(world.OldDirectorId, world.Ended, CourseAction.AssignStaff)).ShouldBe(CourseAccessDecision.NotLinked);
    }

    // The previous director still has everything, the person has no CourseDirector role and no department.
    private async Task NothingChangedAsync(World world)
    {
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.UserId == world.NewPersonId && r.ScopeId != Guid.Empty))).ShouldBe(0);
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.UserId == world.NewPersonId))).ShouldBe(1); // the Lecturer marker only
        (await QueryAsync(db => db.Users.AsNoTracking().Where(u => u.Id == world.NewPersonId).Select(u => u.DepartmentId).SingleAsync())).ShouldBeNull();
        (await DirectorOfAsync(world.ActiveOne)).ShouldBe(world.OldDirectorId);
        (await DirectorOfAsync(world.ActiveTwo)).ShouldBe(world.OldDirectorId);
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => (a.Action == AuditActions.RoleAssign && a.EntityType == "user") || a.Action == AuditActions.OfferingDirectorChange))).ShouldBe(0);
    }
}
