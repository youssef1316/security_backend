using System.Net;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Courses;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Enrolments;

/// <summary>
/// Who may call the Students Admin routes, and what a Students Admin may NOT touch: every course-scoped route that exists
/// (the staff routes, the test-only content routes) and every cell of the course-action matrix.
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class StudentsAdminAccessTests(TestDatabaseFixture database) : EnrolmentTestBase(database)
{
    /// <summary>Every Students Admin route (method, url, body).</summary>
    private static (HttpMethod Method, string Url, object? Body)[] StudentsAdminRoutes(Guid offeringId, Guid enrolmentId, Guid studentId) =>
    [
        (HttpMethod.Get, "/api/students-admin/offerings", null),
        (HttpMethod.Get, "/api/students-admin/students", null),
        (HttpMethod.Get, $"/api/students-admin/offerings/{offeringId}/enrolments", null),
        (HttpMethod.Post, $"/api/students-admin/offerings/{offeringId}/enrolments", new { studentId }),
        (HttpMethod.Patch, $"/api/students-admin/enrolments/{enrolmentId}", new { status = "withdrawn" }),
    ];

    [DbFact]
    public async Task Anonymous_gets_401_and_every_other_role_gets_403_on_every_students_admin_route()
    {
        var studentId = await NewStudentAsync("stu@example.edu");
        var enrolmentId = await EnrolOkAsync(studentId);
        var routes = StudentsAdminRoutes(OfferingId, enrolmentId, studentId);

        using var anonymous = NewClient();
        foreach (var (method, url, body) in routes)
        {
            using var response = await anonymous.SendAsync(method, url, body, withCsrf: false);
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, $"anonymous {method} {url}");
        }

        var enrolmentsBefore = await EnrolmentCountAsync();
        var auditBefore = await AuditCountAsync(AuditActions.StudentAssign) + await AuditCountAsync(AuditActions.EnrolmentUpdate);
        var others = new[] { RoleNames.Student, RoleNames.TA, RoleNames.Lecturer, RoleNames.CourseDirector, RoleNames.SystemAdmin };
        foreach (var role in others)
        {
            using var client = (await NewUserLoggedInAsync($"{role.ToLowerInvariant()}.caller@example.edu", role)).Client;
            foreach (var (method, url, body) in routes)
            {
                using var response = await client.SendAsync(method, url, body);
                response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{role}: {method} {url}");
            }
        }

        (await EnrolmentCountAsync()).ShouldBe(enrolmentsBefore);
        (await AuditCountAsync(AuditActions.StudentAssign) + await AuditCountAsync(AuditActions.EnrolmentUpdate)).ShouldBe(auditBefore);
        (await EnrolmentRowAsync(enrolmentId)).Status.ShouldBe(SecureLearn.Domain.Enums.EnrolmentStatus.Active);
    }

    [DbFact]
    public async Task A_students_admin_is_403_on_every_course_scoped_route_that_exists_for_any_offering_id()
    {
        var someUser = Guid.NewGuid();
        var unknownOffering = Guid.NewGuid();
        var routes = new List<(HttpMethod Method, string Url, object? Body)>();
        foreach (var offering in new[] { OfferingId, unknownOffering })
        {
            // The Course Director staff routes (S7) ...
            routes.Add((HttpMethod.Get, $"/api/offerings/{offering}/staff", null));
            routes.Add((HttpMethod.Post, $"/api/offerings/{offering}/staff", new { userId = someUser, role = "TA" }));
            routes.Add((HttpMethod.Delete, $"/api/offerings/{offering}/staff/{someUser}/TA", null));
            // ... and the test-only course-scoped routes that stand in for content / upload / grade-publishing (S9, S10).
            routes.Add((HttpMethod.Get, $"/api/_authz/offerings/{offering}/content", null));
            routes.Add((HttpMethod.Get, $"/api/_authz/offerings/{offering}/upload", null));
            routes.Add((HttpMethod.Get, $"/api/_authz/offerings/{offering}/publish", null));
        }

        var rolesBefore = await QueryAsync(db => db.UserRoles.CountAsync());
        foreach (var (method, url, body) in routes)
        {
            using var response = await Sa.SendAsync(method, url, body);
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{method} {url}");
        }

        (await QueryAsync(db => db.UserRoles.CountAsync())).ShouldBe(rolesBefore);
    }

    [DbFact]
    public async Task Students_admin_and_system_admin_are_forbidden_for_every_course_action_on_a_real_and_an_unknown_offering()
    {
        var systemAdminId = await TestAccounts.CreateAsync(Factory, "root@example.edu", TestAccounts.StrongPassword, "Root Admin", true, RoleNames.SystemAdmin);
        foreach (var userId in new[] { SaId, systemAdminId })
        {
            foreach (var offering in new[] { OfferingId, Guid.NewGuid() })
            {
                foreach (var action in Enum.GetValues<CourseAction>())
                {
                    (await AccessAsync(userId, offering, action)).ShouldBe(CourseAccessDecision.Forbidden, $"{userId} {offering} {action}");
                }
            }
        }
    }

    [DbFact]
    public async Task A_students_admin_with_a_temporary_password_is_blocked_by_the_must_change_gate_until_the_password_is_changed()
    {
        await TestAccounts.CreateWithTemporaryPasswordAsync(
            Factory, "new.sa@example.edu", Factory.Clock.UtcNow.AddHours(72), fullName: "New Admin", roles: RoleNames.StudentsAdmin);
        var studentId = await NewStudentAsync("stu@example.edu");
        using var client = NewClient();
        (await client.LoginAsync("new.sa@example.edu", TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        foreach (var (method, url, body) in StudentsAdminRoutes(OfferingId, Guid.NewGuid(), studentId))
        {
            using var response = await client.SendAsync(method, url, body);
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{method} {url}");
            (await CodeAsync(response)).ShouldBe("password.change_required", $"{method} {url}");
        }

        (await EnrolmentCountAsync()).ShouldBe(0);

        using var change = await client.PostAsync("/api/me/password", new { currentPassword = TestAccounts.StrongPassword, newPassword = TestAccounts.OtherStrongPassword });
        change.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var enrol = await EnrolHttpAsync(studentId, client: client);
        enrol.StatusCode.ShouldBe(HttpStatusCode.Created);
    }
}
