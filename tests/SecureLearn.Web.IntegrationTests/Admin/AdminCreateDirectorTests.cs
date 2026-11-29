using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Admin;

/// <summary>
/// <c>POST /api/admin/users</c> with <c>role = CourseDirector</c>: the department is REQUIRED, the account gets the global
/// CourseDirector role and the D103 handover runs in the same transaction (the shared <c>DirectorHandover</c>, also used by
/// the role route). The Students Admin route can never create a Course Director.
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class AdminCreateDirectorTests(TestDatabaseFixture database) : AdminLifecycleTestBase(database)
{
    [DbFact]
    public async Task Creating_a_course_director_joins_the_department_takes_over_its_active_offerings_and_audits_it()
    {
        var (admin, adminId) = await NewUniqueAdminAsync();
        using var _ = admin;
        var departmentId = await NewDepartmentAsync();
        var (oldDirector, oldDirectorId) = await NewDirectorInAsync(departmentId);
        using var __ = oldDirector;
        var (_, activeOne) = await NewOfferingAsync(oldDirector, ActiveYear, "Semester 1");
        var (_, activeTwo) = await NewOfferingAsync(oldDirector, ActiveYear, "Semester 2");
        var (_, ended) = await NewOfferingAsync(oldDirector, EndedYear, "Semester 1");
        var (otherDepartmentOffering, otherDirectorId) = await OfferingOfAnotherDepartmentAsync();
        Factory.Clock.Advance(TimeSpan.FromSeconds(5));

        var email = UniqueEmail("new.director");
        using var response = await admin.PostAsync("/api/admin/users", new { email, fullName = "Nadia Director", role = "CourseDirector", departmentId });

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var created = await ApiClient.ReadAsync(response);
        var newId = IdOf(created);
        created.GetProperty("temporaryPassword").GetString().ShouldNotBeNullOrWhiteSpace(); // response shape unchanged
        var user = created.GetProperty("user");
        user.GetProperty("departmentId").GetGuid().ShouldBe(departmentId);
        // One global CourseDirector role, plus one course-scope row per offering handed over (the list shows both, like GET /api/me).
        var roles = user.GetProperty("roles").EnumerateArray().ToList();
        roles.Where(r => r.GetProperty("scopeType").GetString() == "global").Select(r => r.GetProperty("role").GetString()).ShouldBe([RoleNames.CourseDirector]);
        roles.Where(r => r.GetProperty("scopeType").GetString() == "course").Select(r => r.GetProperty("scopeId").GetGuid()).Order()
            .ShouldBe(new[] { activeOne, activeTwo }.Order());

        // The two active offerings moved; the ended one and the other department's did not.
        (await DirectorOfAsync(activeOne)).ShouldBe(newId);
        (await DirectorOfAsync(activeTwo)).ShouldBe(newId);
        (await DirectorOfAsync(ended)).ShouldBe(oldDirectorId);
        (await DirectorOfAsync(otherDepartmentOffering)).ShouldBe(otherDirectorId);

        // The previous director's link ended in the same step.
        var oldRow = await QueryAsync(db => db.UserRoles.AsNoTracking().SingleAsync(r => r.UserId == oldDirectorId && r.ScopeId == activeOne));
        oldRow.IsValidAt(Factory.Clock.UtcNow).ShouldBeFalse();
        var newRow = await QueryAsync(db => db.UserRoles.AsNoTracking().SingleAsync(r => r.UserId == newId && r.ScopeId == activeOne));
        newRow.IsValidAt(Factory.Clock.UtcNow).ShouldBeTrue();
        newRow.AssignedBy.ShouldBe(adminId);

        // Audit: user.create (with the handed over offerings, never the password) + one offering.director_change per offering.
        var createAudit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.UserCreate && a.EntityId == newId.ToString()));
        createAudit.UserId.ShouldBe(adminId);
        using var newValues = JsonDocument.Parse(createAudit.NewValues!);
        StringsOf(newValues, "handedOverOfferings").Order().ShouldBe(new[] { activeOne.ToString(), activeTwo.ToString() }.Order());
        StringsOf(newValues, "globalRoles").ShouldBe([RoleNames.CourseDirector]);
        createAudit.NewValues!.ShouldNotContain(created.GetProperty("temporaryPassword").GetString()!);
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.OfferingDirectorChange
            && (a.EntityId == activeOne.ToString() || a.EntityId == activeTwo.ToString())))).ShouldBe(2);
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.OfferingDirectorChange && a.EntityId == ended.ToString()))).ShouldBe(0);

        // The new director can sign in with the temporary password and lists exactly those offerings.
        using var newDirector = NewClient();
        (await newDirector.LoginAsync(email, created.GetProperty("temporaryPassword").GetString()!)).EnsureSuccessStatusCode();
        (await ApiClient.ReadAsync(await newDirector.GetAsync("/api/me"))).GetProperty("departmentId").GetGuid().ShouldBe(departmentId);
    }

    // A director of ANOTHER department with one active offering: it must never move.
    private async Task<(Guid OfferingId, Guid DirectorId)> OfferingOfAnotherDepartmentAsync()
    {
        var otherDepartment = await NewDepartmentAsync();
        var (other, otherId) = await NewDirectorInAsync(otherDepartment);
        using var _ = other;
        var (_, offering) = await NewOfferingAsync(other);
        return (offering, otherId);
    }

    [DbFact]
    public async Task A_department_with_no_offerings_still_creates_the_director_in_that_department()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;
        var departmentId = await NewDepartmentAsync();

        var created = await CreateDirectorAsync(admin, UniqueEmail("lonely.director"), departmentId);

        created.GetProperty("user").GetProperty("departmentId").GetGuid().ShouldBe(departmentId);
        (await QueryAsync(db => db.CourseOfferings.CountAsync(o => o.CourseDirectorId == IdOf(created)))).ShouldBe(0);
    }

    [DbFact]
    public async Task Creating_a_course_director_without_a_department_is_400_on_department_id_and_creates_nothing()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;

        foreach (var departmentId in new Guid?[] { null, Guid.Empty })
        {
            var email = UniqueEmail("nodept");
            using var response = await admin.PostAsync("/api/admin/users", new { email, fullName = "No Dept", role = "CourseDirector", departmentId });

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, $"departmentId={departmentId}");
            (await ApiClient.ReadAsync(response)).GetProperty("errors").TryGetProperty("departmentId", out _).ShouldBeTrue();
            (await QueryAsync(db => db.Users.CountAsync(u => u.Email == email))).ShouldBe(0);
        }
    }

    [DbFact]
    public async Task An_unknown_department_is_department_not_found_on_department_id_and_creates_nothing()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;
        var email = UniqueEmail("ghost.dept");

        using var response = await admin.PostAsync("/api/admin/users", new { email, fullName = "Ghost Dept", role = "CourseDirector", departmentId = Guid.NewGuid() });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await ApiClient.ReadAsync(response);
        problem.GetProperty("code").GetString().ShouldBe("department.not_found");
        problem.GetProperty("errors").TryGetProperty("departmentId", out _).ShouldBeTrue();
        (await QueryAsync(db => db.Users.CountAsync(u => u.Email == email))).ShouldBe(0);
    }

    [DbFact]
    public async Task Other_roles_at_creation_do_no_handover_and_still_take_an_optional_department()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;
        var departmentId = await NewDepartmentAsync();
        var (director, directorId) = await NewDirectorInAsync(departmentId);
        using var ___ = director;
        var (_, offering) = await NewOfferingAsync(director);

        using var response = await admin.PostAsync("/api/admin/users", new { email = UniqueEmail("lecturer"), fullName = "Lee Lecturer", role = "Lecturer", departmentId });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await DirectorOfAsync(offering)).ShouldBe(directorId);
    }

    [DbFact]
    public async Task StudentsAdmin_and_SystemAdmin_are_still_refused_at_creation()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var __ = admin;

        foreach (var role in new[] { "StudentsAdmin", "SystemAdmin", "Nobody", "courseDirector" })
        {
            var email = UniqueEmail("refused");
            using var response = await admin.PostAsync("/api/admin/users", new { email, fullName = "R R", role });

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, role);
            (await ApiClient.ReadAsync(response)).GetProperty("errors").TryGetProperty("role", out _).ShouldBeTrue(role);
            (await QueryAsync(db => db.Users.CountAsync(u => u.Email == email))).ShouldBe(0, role);
        }
    }

    [DbFact]
    public async Task The_students_admin_route_never_creates_a_course_director_whatever_the_body_says()
    {
        var studentsAdminEmail = UniqueEmail("studentsadmin");
        await TestAccounts.CreateAsync(Factory, studentsAdminEmail, TestAccounts.StrongPassword, "Sam Admin", true, RoleNames.StudentsAdmin);
        using var studentsAdmin = NewClient();
        (await studentsAdmin.LoginAsync(studentsAdminEmail, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        var departmentId = await NewDepartmentAsync();
        var email = UniqueEmail("sneaky");

        using var response = await studentsAdmin.PostAsync("/api/students-admin/students/accounts",
            new { email, fullName = "Sneaky Student", role = "CourseDirector", departmentId });

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var created = await ApiClient.ReadAsync(response);
        created.GetProperty("user").GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("role").GetString()).ShouldBe([RoleNames.Student]);
        (await RoleRowsAsync(IdOf(created))).Count.ShouldBe(1); // the global Student marker, nothing else
        (await QueryAsync(db => db.CourseOfferings.CountAsync(o => o.CourseDirectorId == IdOf(created)))).ShouldBe(0);
    }

    private static async Task<JsonElement> CreateDirectorAsync(ApiClient admin, string email, Guid departmentId)
    {
        using var response = await admin.PostAsync("/api/admin/users", new { email, fullName = "New Director", role = "CourseDirector", departmentId });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await ApiClient.ReadAsync(response);
    }
}
