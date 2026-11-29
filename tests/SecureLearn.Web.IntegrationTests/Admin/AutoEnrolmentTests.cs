using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Admin;

/// <summary>
/// D109, automatic enrolment by department: the four triggers (offering created, student created with a department, department
/// changed, student reactivated) and the exclusions (any enrolment row, staff on the offering, inactive, other department).
/// Every department, course and e-mail is unique per call (the shared database is never emptied, D25), so no assertion counts
/// rows it did not create itself.
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class AutoEnrolmentTests(TestDatabaseFixture database) : AdminLifecycleTestBase(database)
{
    private async Task<Guid> NewStudentAsync(Guid? departmentId, bool active = true)
    {
        var id = await TestAccounts.CreateAsync(Factory, UniqueEmail("stud"), TestAccounts.StrongPassword, "Auto Student", active, RoleNames.Student);
        if (departmentId is not null)
        {
            await SetDepartmentAsync(id, departmentId);
        }

        return id;
    }

    private Task<List<Enrolment>> EnrolmentsOfAsync(Guid studentId) =>
        QueryAsync(db => db.Enrolments.AsNoTracking().Where(e => e.StudentId == studentId).ToListAsync());

    private Task<Enrolment?> EnrolmentAsync(Guid studentId, Guid offeringId) =>
        QueryAsync(db => db.Enrolments.AsNoTracking().SingleOrDefaultAsync(e => e.StudentId == studentId && e.OfferingId == offeringId));

    private async Task PatchUserAsync(ApiClient admin, Guid userId, object body)
    {
        using var response = await admin.SendAsync(Patch, $"/api/admin/users/{userId}", body);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private async Task<(ApiClient Client, Guid Id)> NewStudentsAdminAsync()
    {
        var (client, id) = await NewUserLoggedInAsync(UniqueEmail("sa"), RoleNames.StudentsAdmin);
        return (client, id);
    }

    // ---------- trigger a: offering created ----------

    [DbFact]
    public async Task Creating_an_offering_enrols_the_active_students_of_the_courses_department_as_the_director_and_audits_each()
    {
        var departmentId = await NewDepartmentAsync();
        var (director, directorId) = await NewDirectorInAsync(departmentId);
        using var _ = director;
        var inDepartment = await NewStudentAsync(departmentId);
        var anotherInDepartment = await NewStudentAsync(departmentId);
        var inactive = await NewStudentAsync(departmentId, active: false);
        var noDepartment = await NewStudentAsync(null);
        var otherDepartment = await NewStudentAsync(await NewDepartmentAsync());

        var (_, offeringId) = await NewOfferingAsync(director);

        foreach (var id in new[] { inDepartment, anotherInDepartment })
        {
            var row = (await EnrolmentAsync(id, offeringId)).ShouldNotBeNull();
            row.Status.ShouldBe(EnrolmentStatus.Active);
            row.EnrolledBy.ShouldBe(directorId);
        }

        (await EnrolmentAsync(inactive, offeringId)).ShouldBeNull();
        (await EnrolmentAsync(noDepartment, offeringId)).ShouldBeNull();
        (await EnrolmentAsync(otherDepartment, offeringId)).ShouldBeNull();
        (await EnrolmentAsync(directorId, offeringId)).ShouldBeNull(); // the director is never his own student

        // One audit row per enrolment, same action as a manual one, marked automatic.
        var enrolmentIds = (await QueryAsync(db => db.Enrolments.AsNoTracking().Where(e => e.OfferingId == offeringId).Select(e => e.Id).ToListAsync()))
            .Select(id => id.ToString()).ToList();
        enrolmentIds.Count.ShouldBe(2);
        var audits = await QueryAsync(db => db.AuditLogs.AsNoTracking()
            .Where(a => a.Action == AuditActions.StudentAssign && enrolmentIds.Contains(a.EntityId!)).ToListAsync());
        audits.Count.ShouldBe(2);
        audits.ShouldAllBe(a => a.UserId == directorId && a.EntityType == "enrolment");
        foreach (var audit in audits)
        {
            using var values = JsonDocument.Parse(audit.NewValues!);
            values.RootElement.GetProperty("source").GetString().ShouldBe("auto_department");
            values.RootElement.GetProperty("status").GetString().ShouldBe("active");
        }
    }

    [DbFact]
    public async Task Creating_an_offering_keeps_its_response_shape_and_an_offering_that_has_already_ended_enrols_nobody()
    {
        var departmentId = await NewDepartmentAsync();
        var (director, _) = await NewDirectorInAsync(departmentId);
        using var __ = director;
        var student = await NewStudentAsync(departmentId);

        using var course = await director.PostAsync("/api/courses", new { code = UniqueCode("C"), title = "Old Course", credits = 15, description = "x" });
        var courseId = (await ApiClient.ReadAsync(course)).GetProperty("id").GetGuid();
        using var response = await director.PostAsync($"/api/courses/{courseId}/offerings", new { academicYear = EndedYear, term = "Semester 1" });

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var body = await ApiClient.ReadAsync(response);
        body.EnumerateObject().Select(p => p.Name).Order().ShouldBe(
            ["academicYear", "courseCode", "courseId", "courseTitle", "endDate", "id", "passingGrade", "startDate", "term", "weekCount", "weeks"]);
        (await EnrolmentsOfAsync(student)).ShouldBeEmpty();
    }

    [DbFact]
    public async Task A_second_director_of_the_same_department_adding_an_offering_enrols_the_departments_students_too()
    {
        // D104 + D109: the rule follows the COURSE's department, not who created the course.
        var departmentId = await NewDepartmentAsync();
        var (first, _) = await NewDirectorInAsync(departmentId);
        using var __ = first;
        var (courseId, _) = await NewOfferingAsync(first, ActiveYear, "Semester 1");
        var (second, secondId) = await NewDirectorInAsync(departmentId);
        using var ___ = second;
        var student = await NewStudentAsync(departmentId);

        using var response = await second.PostAsync($"/api/courses/{courseId}/offerings", new { academicYear = ActiveYear, term = "Semester 2" });

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var offeringId = (await ApiClient.ReadAsync(response)).GetProperty("id").GetGuid();
        (await EnrolmentAsync(student, offeringId)).ShouldNotBeNull().EnrolledBy.ShouldBe(secondId);
    }

    // ---------- trigger b: student created with a department ----------

    [DbFact]
    public async Task System_admin_creating_a_student_with_a_department_enrols_it_in_the_active_offerings_only_and_the_response_is_unchanged()
    {
        var (admin, adminId) = await NewUniqueAdminAsync();
        using var _ = admin;
        var departmentId = await NewDepartmentAsync();
        var (director, _) = await NewDirectorInAsync(departmentId);
        using var __ = director;
        var (_, active) = await NewOfferingAsync(director, ActiveYear, "Semester 1");
        var (_, ended) = await NewOfferingAsync(director, EndedYear, "Semester 1");
        var otherDepartment = await NewDepartmentAsync();
        var (otherDirector, _) = await NewDirectorInAsync(otherDepartment);
        using var ___ = otherDirector;
        var (_, otherOffering) = await NewOfferingAsync(otherDirector);

        using var response = await admin.PostAsync("/api/admin/users", new
        {
            email = UniqueEmail("new.student"), fullName = "New Student", role = "Student", departmentId,
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var body = await ApiClient.ReadAsync(response);
        body.EnumerateObject().Select(p => p.Name).Order().ShouldBe(["temporaryPassword", "temporaryPasswordExpiresAt", "user"]);
        var studentId = IdOf(body);
        (await EnrolmentAsync(studentId, active)).ShouldNotBeNull().EnrolledBy.ShouldBe(adminId);
        (await EnrolmentAsync(studentId, ended)).ShouldBeNull();
        (await EnrolmentAsync(studentId, otherOffering)).ShouldBeNull();
    }

    [DbFact]
    public async Task Students_admin_creating_a_student_account_with_a_department_enrols_it_and_a_ta_with_a_department_is_not_enrolled()
    {
        var departmentId = await NewDepartmentAsync();
        var (director, _) = await NewDirectorInAsync(departmentId);
        using var __ = director;
        var (_, offeringId) = await NewOfferingAsync(director);
        var (sa, saId) = await NewStudentsAdminAsync();
        using var _ = sa;
        var (admin, _) = await NewUniqueAdminAsync();
        using var ___ = admin;

        using var response = await sa.PostAsync("/api/students-admin/students/accounts", new
        {
            email = UniqueEmail("sa.student"), fullName = "Created By Sa", departmentId,
        });
        using var ta = await admin.PostAsync("/api/admin/users", new { email = UniqueEmail("ta"), fullName = "Some Ta", role = "TA", departmentId });

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        ta.StatusCode.ShouldBe(HttpStatusCode.Created, await ta.Content.ReadAsStringAsync());
        var studentId = IdOf(await ApiClient.ReadAsync(response));
        (await EnrolmentAsync(studentId, offeringId)).ShouldNotBeNull().EnrolledBy.ShouldBe(saId);
        (await EnrolmentAsync(IdOf(await ApiClient.ReadAsync(ta)), offeringId)).ShouldBeNull();
    }

    // ---------- trigger c: department changed ----------

    [DbFact]
    public async Task Changing_a_students_department_enrols_it_in_the_new_department_and_keeps_the_old_enrolments()
    {
        var (admin, adminId) = await NewUniqueAdminAsync();
        using var _ = admin;
        var oldDepartment = await NewDepartmentAsync();
        var newDepartment = await NewDepartmentAsync();
        var (oldDirector, _) = await NewDirectorInAsync(oldDepartment);
        using var __ = oldDirector;
        var (newDirector, _) = await NewDirectorInAsync(newDepartment);
        using var ___ = newDirector;
        var student = await NewStudentAsync(oldDepartment);
        var (_, oldOffering) = await NewOfferingAsync(oldDirector); // the student is enrolled here by trigger a (it was created after the student)
        var (_, newOffering) = await NewOfferingAsync(newDirector);
        (await EnrolmentAsync(student, oldOffering)).ShouldNotBeNull();
        (await EnrolmentAsync(student, newOffering)).ShouldBeNull();

        await PatchUserAsync(admin, student, new { departmentId = newDepartment });

        (await EnrolmentAsync(student, newOffering)).ShouldNotBeNull().EnrolledBy.ShouldBe(adminId);
        (await EnrolmentAsync(student, oldOffering)).ShouldNotBeNull().Status.ShouldBe(EnrolmentStatus.Active); // history stays, nothing is withdrawn
    }

    [DbFact]
    public async Task Students_admin_changing_a_students_department_enrols_it_too()
    {
        var departmentId = await NewDepartmentAsync();
        var (director, _) = await NewDirectorInAsync(departmentId);
        using var __ = director;
        var (_, offeringId) = await NewOfferingAsync(director);
        var (sa, saId) = await NewStudentsAdminAsync();
        using var _ = sa;
        var student = await NewStudentAsync(null);

        using var response = await sa.SendAsync(Patch, $"/api/students-admin/students/accounts/{student}", new { departmentId });

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await EnrolmentAsync(student, offeringId)).ShouldNotBeNull().EnrolledBy.ShouldBe(saId);
    }

    // ---------- trigger d: reactivation ----------

    [DbFact]
    public async Task Reactivating_a_student_enrols_it_in_the_offerings_created_while_it_was_inactive()
    {
        var (admin, adminId) = await NewUniqueAdminAsync();
        using var _ = admin;
        var departmentId = await NewDepartmentAsync();
        var (director, _) = await NewDirectorInAsync(departmentId);
        using var __ = director;
        var student = await NewStudentAsync(departmentId, active: false);
        var (_, offeringId) = await NewOfferingAsync(director);
        (await EnrolmentAsync(student, offeringId)).ShouldBeNull(); // inactive when the offering was created

        await PatchUserAsync(admin, student, new { isActive = true });

        (await EnrolmentAsync(student, offeringId)).ShouldNotBeNull().EnrolledBy.ShouldBe(adminId);
    }

    // ---------- exclusions ----------

    [DbFact]
    public async Task A_student_the_students_admin_withdrew_is_not_added_back_and_the_withdraw_route_still_works()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var _ = admin;
        var (sa, _) = await NewStudentsAdminAsync();
        using var __ = sa;
        var departmentId = await NewDepartmentAsync();
        var (director, _) = await NewDirectorInAsync(departmentId);
        using var ___ = director;
        var student = await NewStudentAsync(departmentId);
        var (_, offeringId) = await NewOfferingAsync(director);
        var enrolment = (await EnrolmentAsync(student, offeringId)).ShouldNotBeNull();

        using var withdraw = await sa.SendAsync(Patch, $"/api/students-admin/enrolments/{enrolment.Id}", new { status = "withdrawn" });
        withdraw.StatusCode.ShouldBe(HttpStatusCode.OK, await withdraw.Content.ReadAsStringAsync());

        // Deactivate and reactivate (trigger d) and move the department away and back (trigger c): the row stays withdrawn.
        await PatchUserAsync(admin, student, new { isActive = false });
        await PatchUserAsync(admin, student, new { isActive = true });
        await PatchUserAsync(admin, student, new { departmentId = await NewDepartmentAsync() });
        await PatchUserAsync(admin, student, new { departmentId });

        var rows = (await EnrolmentsOfAsync(student)).Where(e => e.OfferingId == offeringId).ToList();
        rows.Count.ShouldBe(1);
        rows[0].Id.ShouldBe(enrolment.Id);
        rows[0].Status.ShouldBe(EnrolmentStatus.Withdrawn);
    }

    [DbFact]
    public async Task A_person_who_is_staff_on_an_offering_is_skipped_for_it_but_enrolled_in_the_others()
    {
        var (admin, adminId) = await NewUniqueAdminAsync();
        using var _ = admin;
        var departmentId = await NewDepartmentAsync();
        var (director, directorId) = await NewDirectorInAsync(departmentId);
        using var __ = director;
        var (_, staffOffering) = await NewOfferingAsync(director, ActiveYear, "Semester 1");
        var (_, otherOffering) = await NewOfferingAsync(director, ActiveYear, "Semester 2");

        // A person with the Student marker who also teaches one of the offerings (a TA there), no department yet.
        var person = await NewStudentAsync(null);
        await AddCourseRoleAsync(person, RoleNames.TA, staffOffering, directorId);

        await PatchUserAsync(admin, person, new { departmentId });

        (await EnrolmentAsync(person, staffOffering)).ShouldBeNull(); // D44 / D70: never a student of an offering they grade
        (await EnrolmentAsync(person, otherOffering)).ShouldNotBeNull().EnrolledBy.ShouldBe(adminId);
    }

    [DbFact]
    public async Task A_course_director_with_the_student_marker_is_never_enrolled_in_an_offering_they_direct()
    {
        var (admin, _) = await NewUniqueAdminAsync();
        using var _ = admin;
        var departmentId = await NewDepartmentAsync();
        var (director, directorId) = await NewDirectorInAsync(departmentId);
        using var __ = director;
        var (_, directed) = await NewOfferingAsync(director);

        // Give the director the Student marker and re-trigger the rule with a department change away and back.
        await AddGlobalRoleAsync(directorId, RoleNames.Student);
        await PatchUserAsync(admin, directorId, new { departmentId = await NewDepartmentAsync() });
        await PatchUserAsync(admin, directorId, new { departmentId });

        (await EnrolmentAsync(directorId, directed)).ShouldBeNull();
    }

    private async Task AddGlobalRoleAsync(Guid userId, string role)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var roleId = await db.Roles.Where(r => r.Name == role).Select(r => r.Id).SingleAsync();
        db.UserRoles.Add(UserRole.Global(userId, roleId, null, Factory.Clock.UtcNow.AddMinutes(-1)));
        await db.SaveChangesAsync();
    }
}
