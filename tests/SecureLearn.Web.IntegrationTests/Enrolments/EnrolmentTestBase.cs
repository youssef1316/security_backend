using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Courses;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Enrolments;

/// <summary>
/// Helpers for the Students Admin (S8) tests: a signed-in Students Admin, one offering made through the real Course
/// Director API (so the director link exists), students, and the enrolment routes.
/// </summary>
public abstract class EnrolmentTestBase(TestDatabaseFixture database) : CourseTestBase(database)
{
    protected const string StudentsAdminEmail = "students.admin@example.edu";

    protected ApiClient Sa { get; private set; } = null!;
    protected Guid SaId { get; private set; }
    protected ApiClient Director { get; private set; } = null!;
    protected Guid DirectorId { get; private set; }
    protected Guid OfferingId { get; private set; }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        (Sa, SaId) = await NewUserLoggedInAsync(StudentsAdminEmail, RoleNames.StudentsAdmin);
        (Director, DirectorId) = await NewDirectorAsync();
        var courseId = await CreateCourseAsync(Director);
        OfferingId = await CreateOfferingAsync(Director, courseId);
    }

    public override Task DisposeAsync()
    {
        Sa.Dispose();
        Director.Dispose();
        return base.DisposeAsync();
    }

    /// <summary>An activated account holding the global Student role.</summary>
    protected Task<Guid> NewStudentAsync(string email, string fullName = "Stu Dent", bool active = true, params string[] extraRoles) =>
        TestAccounts.CreateAsync(Factory, email, TestAccounts.StrongPassword, fullName, active, [RoleNames.Student, .. extraRoles]);

    protected Task<HttpResponseMessage> EnrolHttpAsync(Guid studentId, Guid? offeringId = null, ApiClient? client = null) =>
        (client ?? Sa).PostAsync($"/api/students-admin/offerings/{offeringId ?? OfferingId}/enrolments", new { studentId });

    protected Task<HttpResponseMessage> PatchStatusAsync(Guid enrolmentId, string? status) =>
        Sa.SendAsync(HttpMethod.Patch, $"/api/students-admin/enrolments/{enrolmentId}", new { status });

    /// <summary>POST an enrolment and assert 201; returns the enrolment id.</summary>
    protected async Task<Guid> EnrolOkAsync(Guid studentId, Guid? offeringId = null)
    {
        using var response = await EnrolHttpAsync(studentId, offeringId);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await BodyAsync(response)).GetProperty("id").GetGuid();
    }

    protected Task<Enrolment> EnrolmentRowAsync(Guid enrolmentId) =>
        QueryAsync(db => db.Enrolments.AsNoTracking().SingleAsync(e => e.Id == enrolmentId));

    protected Task<int> EnrolmentCountAsync() => QueryAsync(db => db.Enrolments.CountAsync());

    protected Task<int> AuditCountAsync(string action) => QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == action));

    /// <summary>The id of the (single) enrolment row a test seeded straight into the database.</summary>
    protected Task<Guid> OnlyEnrolmentIdAsync() => QueryAsync(db => db.Enrolments.Select(e => e.Id).SingleAsync());

    /// <summary>Assigns TA / Lecturer through the real Course Director route (asserts 201).</summary>
    protected async Task AssignStaffOkAsync(Guid userId, string role, Guid? offeringId = null)
    {
        using var response = await Director.PostAsync($"/api/offerings/{offeringId ?? OfferingId}/staff", new { userId, role });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    /// <summary>GET of the test-only course-scoped route (ViewContent), as <paramref name="client"/>. Stands in for the S9 content routes.</summary>
    protected static Task<HttpResponseMessage> ViewContentAsync(ApiClient client, Guid offeringId) =>
        client.GetAsync($"/api/_authz/offerings/{offeringId}/content");

    protected static async Task<string> CodeAsync(HttpResponseMessage response) =>
        (await ApiClient.ReadAsync(response)).GetProperty("code").GetString()!;

    protected static JsonElement Item(JsonElement page, int index) => page.GetProperty("items")[index];
}
