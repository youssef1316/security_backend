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

/// <summary>The Students Admin's student-account routes under <c>/api/students-admin/students/accounts</c> (D101).</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class StudentsAdminAccountsTests(TestDatabaseFixture database) : AdminTestBase(database)
{
    private const string BaseUrl = "/api/students-admin/students/accounts";
    private const string StudentEmail = "stella.student@example.edu";

    private async Task<(ApiClient Client, Guid Id)> NewStudentsAdminAsync(string email = "sa.one@example.edu") =>
        await NewUserLoggedInAsync(email, RoleNames.StudentsAdmin);

    private Task<Guid> NewStudentAsync(string email = StudentEmail, bool active = true) =>
        TestAccounts.CreateAsync(Factory, email, TestAccounts.StrongPassword, "Stella Student", active, RoleNames.Student);

    private async Task<int> AuditCountAsync() => await QueryAsync(db => db.AuditLogs.CountAsync());

    // ---------- create ----------

    [DbFact]
    public async Task Creating_a_student_gives_only_the_student_role_even_when_a_role_is_sent_and_returns_the_temporary_password_once()
    {
        var (sa, saId) = await NewStudentsAdminAsync();
        using var _ = sa;

        // "role" is not part of the request: sending SystemAdmin must change nothing.
        using var response = await sa.PostAsync(BaseUrl, new
        {
            email = "new.student@example.edu", fullName = "New Student", universityId = "U-77", role = "SystemAdmin", isActive = false,
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var body = await ApiClient.ReadAsync(response);
        body.EnumerateObject().Select(p => p.Name).Order().ShouldBe(["temporaryPassword", "temporaryPasswordExpiresAt", "user"]);
        var user = body.GetProperty("user");
        user.GetProperty("mustChangePassword").GetBoolean().ShouldBeTrue();
        user.GetProperty("isActive").GetBoolean().ShouldBeTrue();
        user.GetProperty("universityId").GetString().ShouldBe("U-77");
        var roles = user.GetProperty("roles").EnumerateArray().ToList();
        roles.Count.ShouldBe(1);
        roles[0].GetProperty("role").GetString().ShouldBe(RoleNames.Student);
        roles[0].GetProperty("scopeType").GetString().ShouldBe("global");
        var password = body.GetProperty("temporaryPassword").GetString()!;
        password.Length.ShouldBe(16);
        body.GetProperty("temporaryPasswordExpiresAt").GetDateTimeOffset()
            .ShouldBeInRange(Factory.Clock.UtcNow.AddHours(71), Factory.Clock.UtcNow.AddHours(73));

        // Stored: exactly one role row (Student, global), the flag, and the audit row with the caller as actor.
        var id = user.GetProperty("id").GetGuid();
        var names = await QueryAsync(db => (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where ur.UserId == id select r.Name).ToListAsync());
        names.ShouldBe([RoleNames.Student]);
        (await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id))).MustChangePassword.ShouldBeTrue();
        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.UserCreate));
        audit.UserId.ShouldBe(saId);
        audit.EntityId.ShouldBe(id.ToString());
        audit.NewValues!.ShouldNotContain(password);
        Factory.Logs.Everything().ShouldNotContain(password);

        // The new student can log in with the temporary password and must change it.
        using var fresh = NewClient();
        using var login = await fresh.LoginAsync("new.student@example.edu", password);
        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(login)).GetProperty("user").GetProperty("mustChangePassword").GetBoolean().ShouldBeTrue();
    }

    [DbFact]
    public async Task Creating_a_student_validates_the_input_and_refuses_duplicates()
    {
        var (sa, _) = await NewStudentsAdminAsync();
        using var _ = sa;
        await NewStudentAsync();

        (await sa.PostAsync(BaseUrl, new { email = "not-an-email", fullName = "X Y" })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await sa.PostAsync(BaseUrl, new { email = "a@example.edu", fullName = "" })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var duplicate = await sa.PostAsync(BaseUrl, new { email = StudentEmail, fullName = "Dup Licate" });
        duplicate.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeOf(duplicate)).ShouldBe("user.email_taken");
    }

    [DbFact]
    public async Task Writes_need_a_csrf_token()
    {
        var (sa, _) = await NewStudentsAdminAsync();
        using var _ = sa;
        var studentId = await NewStudentAsync();

        (await sa.PostAsync(BaseUrl, new { email = "a@example.edu", fullName = "Ann Lee" }, withCsrf: false)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await sa.SendAsync(Patch, $"{BaseUrl}/{studentId}", new { fullName = "Other Name" }, withCsrf: false)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await sa.PostAsync($"{BaseUrl}/{studentId}/temporary-password", new { }, withCsrf: false)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await sa.PostAsync($"{BaseUrl}/{studentId}/sessions/revoke", new { }, withCsrf: false)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- list ----------

    [DbFact]
    public async Task The_list_returns_student_accounts_only_with_the_admin_fields_and_supports_search_and_paging()
    {
        var (sa, saId) = await NewStudentsAdminAsync();
        using var _ = sa;
        var s1 = await NewStudentAsync("ann.student@example.edu");
        await NewStudentAsync("bob.student@example.edu", active: false); // inactive students are listed
        await NewStudentAsync("cara.student@example.edu");
        // Everyone else must be invisible.
        await TestAccounts.CreateAsync(Factory, "ta@example.edu", TestAccounts.StrongPassword, "Tess TA", true, RoleNames.TA);
        await TestAccounts.CreateAsync(Factory, "lecturer@example.edu", TestAccounts.StrongPassword, "Lee Lecturer", true, RoleNames.Lecturer);
        await TestAccounts.CreateAsync(Factory, "director@example.edu", TestAccounts.StrongPassword, "Dee Director", true, RoleNames.CourseDirector);
        await TestAccounts.CreateAsync(Factory, "sysadmin@example.edu", TestAccounts.StrongPassword, "Sys Admin", true, RoleNames.SystemAdmin);
        await TestAccounts.CreateAsync(Factory, "norole@example.edu", TestAccounts.StrongPassword, "No Role", true);
        await TestAccounts.CreateAsync(Factory, "student.ta@example.edu", TestAccounts.StrongPassword, "Student And TA", true, RoleNames.Student, RoleNames.TA);
        await TestAccounts.CreateAsync(Factory, "student.sa@example.edu", TestAccounts.StrongPassword, "Student And SA", true, RoleNames.Student, RoleNames.StudentsAdmin);
        var deleted = await NewStudentAsync("deleted.student@example.edu");
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Users.SingleAsync(u => u.Id == deleted)).MarkDeleted(Factory.Clock.UtcNow);
            await db.SaveChangesAsync();
        }

        using var response = await sa.GetAsync(BaseUrl);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync();
        var json = JsonDocument.Parse(text).RootElement;
        json.GetProperty("totalCount").GetInt32().ShouldBe(3);
        var items = json.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => i.GetProperty("email").GetString()).Order().ShouldBe(
            ["ann.student@example.edu", "bob.student@example.edu", "cara.student@example.edu"]);
        foreach (var item in items)
        {
            item.EnumerateObject().Select(p => p.Name).Order().ShouldBe(
                ["createdAt", "departmentId", "email", "fullName", "id", "isActive", "isLockedOut", "mustChangePassword", "roles", "universityId"]);
            item.GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("role").GetString()).ShouldBe([RoleNames.Student]);
        }

        items.Single(i => i.GetProperty("id").GetGuid() == s1).GetProperty("isActive").GetBoolean().ShouldBeTrue();
        text.ShouldNotContain("passwordHash", Case.Insensitive);
        text.ShouldNotContain("securityStamp", Case.Insensitive);
        saId.ShouldNotBe(Guid.Empty);

        var page2 = await ApiClient.ReadAsync(await sa.GetAsync($"{BaseUrl}?pageSize=2&page=2"));
        page2.GetProperty("totalCount").GetInt32().ShouldBe(3);
        page2.GetProperty("items").GetArrayLength().ShouldBe(1);

        var search = await ApiClient.ReadAsync(await sa.GetAsync($"{BaseUrl}?q=bob"));
        search.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("email").GetString()).ShouldBe(["bob.student@example.edu"]);
        // A staff account never shows up, not even when searched by name.
        (await ApiClient.ReadAsync(await sa.GetAsync($"{BaseUrl}?q=Tess"))).GetProperty("totalCount").GetInt32().ShouldBe(0);

        (await sa.GetAsync($"{BaseUrl}?pageSize=101")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- update / reset / revoke on a student ----------

    [DbFact]
    public async Task A_student_can_be_patched_deactivated_and_reactivated_with_audit_rows_for_the_caller()
    {
        var (sa, saId) = await NewStudentsAdminAsync();
        using var _ = sa;
        var studentId = await NewStudentAsync();
        using var session = NewClient();
        (await session.LoginAsync(StudentEmail, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        using var renamed = await sa.SendAsync(Patch, $"{BaseUrl}/{studentId}", new { fullName = "Stella Renamed", universityId = "U-9" });
        renamed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(renamed)).GetProperty("fullName").GetString().ShouldBe("Stella Renamed");

        using var off = await sa.SendAsync(Patch, $"{BaseUrl}/{studentId}", new { isActive = false });
        off.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(off)).GetProperty("isActive").GetBoolean().ShouldBeFalse();
        (await session.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized); // sessions ended

        // A deactivated student is still a student account: it can be reactivated.
        using var on = await sa.SendAsync(Patch, $"{BaseUrl}/{studentId}", new { isActive = true });
        on.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(on)).GetProperty("isActive").GetBoolean().ShouldBeTrue();

        var actions = await QueryAsync(db => db.AuditLogs.AsNoTracking().Where(a => a.Action != AuditActions.LoginSucceeded).OrderBy(a => a.Id).Select(a => new { a.Action, a.UserId, a.EntityId }).ToListAsync());
        actions.Select(a => a.Action).ShouldBe([AuditActions.UserUpdate, AuditActions.UserDeactivate, AuditActions.SessionRevoke, AuditActions.UserReactivate]);
        actions.ShouldAllBe(a => a.UserId == saId && a.EntityId == studentId.ToString());

        (await sa.SendAsync(Patch, $"{BaseUrl}/{studentId}", new { })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [DbFact]
    public async Task A_new_temporary_password_ends_the_students_sessions_and_forces_a_change()
    {
        var (sa, saId) = await NewStudentsAdminAsync();
        using var _ = sa;
        var studentId = await NewStudentAsync();
        using var session = NewClient();
        (await session.LoginAsync(StudentEmail, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        using var response = await sa.PostAsync($"{BaseUrl}/{studentId}/temporary-password");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ApiClient.ReadAsync(response);
        body.EnumerateObject().Select(p => p.Name).Order().ShouldBe(["temporaryPassword", "temporaryPasswordExpiresAt", "userId"]);
        var password = body.GetProperty("temporaryPassword").GetString()!;
        (await session.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == studentId))).MustChangePassword.ShouldBeTrue();
        var reset = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.UserPasswordReset));
        reset.UserId.ShouldBe(saId);
        (await QueryAsync(db => db.AuditLogs.AsNoTracking().ToListAsync())).ShouldAllBe(a => !(a.NewValues + " " + a.OldValues).Contains(password));
        Factory.Logs.Everything().ShouldNotContain(password);

        using var fresh = NewClient();
        (await fresh.LoginAsync(StudentEmail, password)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [DbFact]
    public async Task A_deactivated_student_gets_no_temporary_password()
    {
        var (sa, _) = await NewStudentsAdminAsync();
        using var _ = sa;
        var studentId = await NewStudentAsync(active: false);

        using var response = await sa.PostAsync($"{BaseUrl}/{studentId}/temporary-password");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeOf(response)).ShouldBe("user.inactive");
    }

    [DbFact]
    public async Task Force_logout_ends_every_session_of_the_student_and_reports_the_count()
    {
        var (sa, saId) = await NewStudentsAdminAsync();
        using var admin = sa;
        var studentId = await NewStudentAsync();
        using var laptop = NewClient();
        using var phone = NewClient();
        (await laptop.LoginAsync(StudentEmail, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        (await phone.LoginAsync(StudentEmail, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        using var response = await admin.PostAsync($"{BaseUrl}/{studentId}/sessions/revoke");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(response)).GetProperty("revokedCount").GetInt32().ShouldBe(2);
        (await laptop.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await phone.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.SessionRevoke));
        audit.UserId.ShouldBe(saId);
    }

    // ---------- the target must be a student account ----------

    [DbFact]
    public async Task Every_account_that_is_not_a_student_account_is_the_same_404_and_nothing_changes()
    {
        var (sa, saId) = await NewStudentsAdminAsync();
        using var _ = sa;

        var targets = new Dictionary<string, Guid>
        {
            ["ta"] = await TestAccounts.CreateAsync(Factory, "ta@example.edu", TestAccounts.StrongPassword, "Tess TA", true, RoleNames.TA),
            ["lecturer"] = await TestAccounts.CreateAsync(Factory, "lecturer@example.edu", TestAccounts.StrongPassword, "Lee Lecturer", true, RoleNames.Lecturer),
            ["director"] = await TestAccounts.CreateAsync(Factory, "director@example.edu", TestAccounts.StrongPassword, "Dee Director", true, RoleNames.CourseDirector),
            ["otherSa"] = await TestAccounts.CreateAsync(Factory, "sa.two@example.edu", TestAccounts.StrongPassword, "Other SA", true, RoleNames.StudentsAdmin),
            ["sysadmin"] = await TestAccounts.CreateAsync(Factory, "sysadmin@example.edu", TestAccounts.StrongPassword, "Sys Admin", true, RoleNames.SystemAdmin),
            ["studentAndTa"] = await TestAccounts.CreateAsync(Factory, "student.ta@example.edu", TestAccounts.StrongPassword, "Student TA", true, RoleNames.Student, RoleNames.TA),
            ["studentAndSysadmin"] = await TestAccounts.CreateAsync(Factory, "student.sys@example.edu", TestAccounts.StrongPassword, "Student Sys", true, RoleNames.Student, RoleNames.SystemAdmin),
            ["noRole"] = await TestAccounts.CreateAsync(Factory, "norole@example.edu", TestAccounts.StrongPassword, "No Role", true),
            ["inactiveTa"] = await TestAccounts.CreateAsync(Factory, "inactive.ta@example.edu", TestAccounts.StrongPassword, "Inactive TA", false, RoleNames.TA),
            ["self"] = saId,
            ["unknown"] = Guid.NewGuid(),
        };
        targets["studentWithCourseTa"] = await NewStudentAsync("student.course.ta@example.edu");
        await GrantCourseTaAsync(targets["studentWithCourseTa"], validUntil: null);

        var usersBefore = await QueryAsync(db => db.Users.AsNoTracking().OrderBy(u => u.Email).Select(u => u.Email + "|" + u.FullName + "|" + u.IsActive + "|" + u.SecurityStamp).ToListAsync());
        var auditBefore = await AuditCountAsync();
        var rolesBefore = await QueryAsync(db => db.UserRoles.CountAsync());

        foreach (var (name, id) in targets)
        {
            foreach (var (label, response) in new[]
                     {
                         ("patch", await sa.SendAsync(Patch, $"{BaseUrl}/{id}", new { fullName = "Hacked Name", isActive = false })),
                         ("reset", await sa.PostAsync($"{BaseUrl}/{id}/temporary-password")),
                         ("revoke", await sa.PostAsync($"{BaseUrl}/{id}/sessions/revoke")),
                     })
            {
                using (response)
                {
                    response.StatusCode.ShouldBe(HttpStatusCode.NotFound, $"{label} {name}");
                    (await CodeOf(response)).ShouldBe("student_account.not_found", $"{label} {name}");
                }
            }
        }

        (await QueryAsync(db => db.Users.AsNoTracking().OrderBy(u => u.Email).Select(u => u.Email + "|" + u.FullName + "|" + u.IsActive + "|" + u.SecurityStamp).ToListAsync()))
            .ShouldBe(usersBefore);
        (await AuditCountAsync()).ShouldBe(auditBefore);
        (await QueryAsync(db => db.UserRoles.CountAsync())).ShouldBe(rolesBefore);
        (await sa.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.OK); // the caller's own session survived
    }

    [DbFact]
    public async Task A_student_whose_staff_grant_has_ended_is_a_student_account_again()
    {
        var (sa, _) = await NewStudentsAdminAsync();
        using var _ = sa;
        var studentId = await NewStudentAsync();
        await GrantCourseTaAsync(studentId, validUntil: Factory.Clock.UtcNow.AddDays(-1)); // ended yesterday

        using var response = await sa.SendAsync(Patch, $"{BaseUrl}/{studentId}", new { fullName = "Still Student" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(await sa.GetAsync($"{BaseUrl}?q=Still"))).GetProperty("totalCount").GetInt32().ShouldBe(1);
    }

    [DbFact]
    public async Task The_students_admin_has_no_role_routes_and_cannot_use_the_system_admin_routes()
    {
        var (sa, _) = await NewStudentsAdminAsync();
        using var _ = sa;
        var studentId = await NewStudentAsync();

        // No role routes exist under the students-admin prefix (404 or 405, never a success).
        using var assign = await sa.PostAsync($"{BaseUrl}/{studentId}/roles", new { role = "SystemAdmin" });
        ((int)assign.StatusCode).ShouldBeOneOf(404, 405);
        using var revoke = await sa.DeleteAsync($"{BaseUrl}/{studentId}/roles/Student");
        ((int)revoke.StatusCode).ShouldBeOneOf(404, 405);

        // The System Admin routes still refuse the Students Admin.
        (await sa.GetAsync("/api/admin/users")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await sa.PostAsync($"/api/admin/users/{studentId}/roles", new { role = "SystemAdmin" })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await QueryAsync(db => db.UserRoles.CountAsync(ur => ur.UserId == studentId))).ShouldBe(1);
    }

    [DbFact]
    public async Task The_system_admin_routes_are_unchanged_they_still_reach_staff_and_the_system_admin_cannot_use_the_student_routes()
    {
        var (admin, _) = await NewAdminAsync();
        using var _ = admin;
        var taId = await TestAccounts.CreateAsync(Factory, "ta@example.edu", TestAccounts.StrongPassword, "Tess TA", true, RoleNames.TA);

        using var patched = await admin.SendAsync(Patch, $"/api/admin/users/{taId}", new { fullName = "Tess Renamed" });
        patched.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var reset = await admin.PostAsync($"/api/admin/users/{taId}/temporary-password");
        reset.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var unknown = await admin.SendAsync(Patch, $"/api/admin/users/{Guid.NewGuid()}", new { fullName = "Nobody Here" });
        (await CodeOf(unknown)).ShouldBe("user.not_found");

        (await admin.GetAsync(BaseUrl)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await admin.PostAsync(BaseUrl, new { email = "a@example.edu", fullName = "Ann Lee" })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    // Gives the user a course-scope TA row on a freshly made offering (a row that is still open unless validUntil is in the past).
    private async Task GrantCourseTaAsync(Guid userId, DateTimeOffset? validUntil)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = Factory.Clock.UtcNow;
        var directorId = await TestAccounts.CreateAsync(Factory, $"dir.{Guid.NewGuid():N}@example.edu", TestAccounts.StrongPassword, "Course Director", true);
        var department = Department.Create($"D{Random.Shared.Next(100, 999)}", "Some Department", "Science", now);
        db.Departments.Add(department);
        var course = Course.Create(department.Id, null, $"C{Random.Shared.Next(1000, 9999)}", "Some Course", 10, null, directorId);
        db.Courses.Add(course);
        var offering = CourseOffering.Create(course.Id, directorId, "2025/26", "Semester 1");
        db.CourseOfferings.Add(offering);
        await db.SaveChangesAsync();

        var taRole = await db.Roles.SingleAsync(r => r.Name == RoleNames.TA);
        db.UserRoles.Add(UserRole.ForOffering(userId, taRole.Id, offering.Id, null, now.AddDays(-30), validUntil));
        await db.SaveChangesAsync();
    }
}
