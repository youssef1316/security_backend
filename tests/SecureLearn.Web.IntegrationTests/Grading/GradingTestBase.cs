using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Content;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Grading;

/// <summary>
/// Helpers for the submissions and grades (S10) tests. Builds on the S9 base: offering A (<c>OfferingId</c>) and B
/// (<c>OfferingB</c>), a Course Director (<c>Director</c>, director of both) and a Students Admin. <see cref="NewWorldAsync"/> adds
/// a TA, a Lecturer, an enrolled student and one assignment (max mark 100) on offering A, all created through the real API.
/// </summary>
public abstract class GradingTestBase(TestDatabaseFixture database) : ContentTestBase(database)
{
    protected sealed record World(
        ApiClient Ta, Guid TaId, ApiClient Lecturer, Guid LecturerId, ApiClient Student, Guid StudentId, Guid EnrolmentId, Guid Assignment);

    protected async Task<World> NewWorldAsync(DateTimeOffset? dueAt = null)
    {
        var (ta, taId) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (lecturer, lecturerId) = await NewStaffAsync("lecturer.one@example.edu", RoleNames.Lecturer, OfferingId);
        var (student, studentId, enrolments) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);
        var assignment = await NewAssignmentAsync(ta, OfferingId, dueAt);
        return new World(ta, taId, lecturer, lecturerId, student, studentId, enrolments[0], assignment);
    }

    protected async Task<Guid> NewAssignmentAsync(ApiClient staff, Guid offering, DateTimeOffset? dueAt = null, decimal maxMark = 100)
    {
        using var response = await staff.PostAsync($"/api/offerings/{offering}/assignments", new
        {
            title = "Essay 1",
            dueAt = (dueAt ?? Factory.Clock.UtcNow.AddDays(3)).ToString("O"),
            maxMark,
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await ApiClient.ReadAsync(response)).GetProperty("id").GetGuid();
    }

    // ---------- requests ----------

    protected static async Task<HttpResponseMessage> SubmitAsync(
        ApiClient student, Guid offering, Guid assignment, string fileName, byte[] bytes, bool withCsrf = true)
    {
        // Awaited inside the using: the body must stay alive until the request has been sent.
        using var content = Multipart(fileName, bytes);
        return await student.SendContentAsync(HttpMethod.Post, $"/api/offerings/{offering}/assignments/{assignment}/submissions", content, withCsrf);
    }

    /// <summary>Submits a valid PDF (asserts 201) and returns the submission id.</summary>
    protected static async Task<Guid> SubmitOkAsync(ApiClient student, Guid offering, Guid assignment, string fileName = "essay.pdf", string extra = "")
    {
        using var response = await SubmitAsync(student, offering, assignment, fileName, PdfBytes(extra));
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await ApiClient.ReadAsync(response)).GetProperty("id").GetGuid();
    }

    protected static Task<HttpResponseMessage> PutGradeAsync(ApiClient client, Guid offering, Guid submission, decimal? mark, string? feedback = null) =>
        client.SendAsync(HttpMethod.Put, $"/api/offerings/{offering}/submissions/{submission}/grade", new { mark, feedback });

    protected static Task<HttpResponseMessage> PatchGradeAsync(ApiClient client, Guid offering, Guid submission, string? ifMatch, object body) =>
        client.SendAsync(
            HttpMethod.Patch, $"/api/offerings/{offering}/submissions/{submission}/grade", body,
            headers: ifMatch is null ? null : new Dictionary<string, string> { ["If-Match"] = ifMatch });

    protected static Task<HttpResponseMessage> PublishAllAsync(ApiClient client, Guid offering, Guid assignment) =>
        client.PostAsync($"/api/offerings/{offering}/assignments/{assignment}/grades/publish");

    protected static Task<HttpResponseMessage> StaffListAsync(ApiClient client, Guid offering, Guid assignment, string query = "") =>
        client.GetAsync($"/api/offerings/{offering}/assignments/{assignment}/submissions{query}");

    /// <summary>PUT a draft (asserts 200) and returns its ETag.</summary>
    protected static async Task<string> DraftOkAsync(ApiClient staff, Guid offering, Guid submission, decimal mark, string? feedback = null)
    {
        using var response = await PutGradeAsync(staff, offering, submission, mark, feedback);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return ETagOf(response);
    }

    /// <summary>
    /// Publishes ALL drafts of the submission's assignment (the only way to publish; asserts 200) and returns the ETag of THIS
    /// submission's grade. Every latest submission of that assignment must already have a grade, or the publish is 409.
    /// </summary>
    protected async Task<string> PublishOkAsync(ApiClient lecturer, Guid offering, Guid submission)
    {
        var assignment = (await SubmissionsAsync()).Single(s => s.Id == submission).AssignmentId;
        using var response = await PublishAllAsync(lecturer, offering, assignment);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

        var list = await GetOkAsync(lecturer, $"/api/offerings/{offering}/assignments/{assignment}/submissions?pageSize=100");
        var item = list.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == submission);
        return item.GetProperty("grade").GetProperty("etag").GetString()!;
    }

    protected static string ETagOf(HttpResponseMessage response) =>
        response.Headers.ETag?.Tag ?? throw new InvalidOperationException("The response has no ETag header.");

    // ---------- reads ----------

    protected static async Task<JsonElement> JsonAsync(HttpResponseMessage response) => await ApiClient.ReadAsync(response);

    protected static async Task<JsonElement> GetOkAsync(ApiClient client, string url)
    {
        using var response = await client.GetAsync(url);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return await ApiClient.ReadAsync(response);
    }

    protected static Task<JsonElement> StudentGradesAsync(ApiClient student) => GetOkAsync(student, "/api/student/grades");

    protected static async Task<int> CountOfAsync(Task<JsonElement> page) => (await page).GetProperty("totalCount").GetInt32();

    protected Task<Grade[]> GradesAsync() => QueryAsync(async db => await db.Grades.AsNoTracking().OrderBy(g => g.Id).ToArrayAsync());

    protected Task<Submission[]> SubmissionsAsync() =>
        QueryAsync(async db => await db.Submissions.AsNoTracking().OrderBy(s => s.StudentId).ThenBy(s => s.AttemptNo).ToArrayAsync());

    protected static decimal OldMark(AuditLog row) => JsonDocument.Parse(row.OldValues!).RootElement.GetProperty("mark").GetDecimal();

    protected static decimal NewMark(AuditLog row) => JsonDocument.Parse(row.NewValues!).RootElement.GetProperty("mark").GetDecimal();
}
