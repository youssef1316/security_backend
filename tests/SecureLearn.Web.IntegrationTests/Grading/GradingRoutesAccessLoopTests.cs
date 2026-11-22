using System.Net;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Grading;

/// <summary>
/// The S10 part of the "no access" loops: every submission and grade route, for the System Admin, the Students Admin
/// (both 403, whatever the id) and an anonymous caller (401). One pass; nothing may change.
/// (S9's <c>ContentRoutesAccessLoopTests</c> does the same for the content routes.)
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class GradingRoutesAccessLoopTests(TestDatabaseFixture database) : GradingTestBase(database)
{
    [DbFact]
    public async Task System_admin_and_students_admin_get_403_and_anonymous_gets_401_on_every_submission_and_grade_route()
    {
        var w = await NewWorldAsync();
        var submission = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);
        var tag = await DraftOkAsync(w.Ta, OfferingId, submission, 60);
        var (systemAdmin, _) = await NewAdminAsync();
        using var anonymous = NewClient();
        await anonymous.FetchCsrfAsync();

        var o = OfferingId;
        var a = w.Assignment;
        var gradeBody = new { mark = 99m, feedback = "x" };
        (HttpMethod Method, string Url, object? Body)[] routes =
        [
            (HttpMethod.Get, $"/api/offerings/{o}/assignments/{a}/submissions", null),
            (HttpMethod.Get, $"/api/offerings/{o}/submissions/{submission}/download", null),
            (HttpMethod.Put, $"/api/offerings/{o}/submissions/{submission}/grade", gradeBody),
            (HttpMethod.Patch, $"/api/offerings/{o}/submissions/{submission}/grade", gradeBody),
            (HttpMethod.Post, $"/api/offerings/{o}/submissions/{submission}/grade/publish", new { }),
            (HttpMethod.Post, $"/api/offerings/{o}/assignments/{a}/grades/publish", new { }),
            (HttpMethod.Get, "/api/student/submissions", null),
            (HttpMethod.Get, $"/api/student/submissions/{submission}/download", null),
            (HttpMethod.Get, "/api/student/grades", null),
        ];
        var ifMatch = new Dictionary<string, string> { ["If-Match"] = tag };

        foreach (var (role, client, expected) in new[]
                 {
                     ("students admin", Sa, HttpStatusCode.Forbidden),
                     ("system admin", systemAdmin, HttpStatusCode.Forbidden),
                     ("anonymous", anonymous, HttpStatusCode.Unauthorized),
                 })
        {
            foreach (var (method, url, body) in routes)
            {
                using var response = await client.SendAsync(method, url, body, headers: method == HttpMethod.Patch ? ifMatch : null);
                response.StatusCode.ShouldBe(expected, $"{role} {method} {url}");
            }

            using var submit = await SubmitAsync(client, o, a, "x.pdf", PdfBytes("intruder"));
            submit.StatusCode.ShouldBe(expected, $"{role} submit");
        }

        // The same for an offering id that does not exist: still the same answer, so nothing about the id leaks.
        using var unknown = await systemAdmin.GetAsync($"/api/offerings/{Guid.NewGuid()}/assignments/{a}/submissions");
        unknown.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        (await SubmissionsAsync()).ShouldHaveSingleItem();
        var grade = (await GradesAsync()).ShouldHaveSingleItem();
        grade.Mark.ShouldBe(60m);
        grade.Status.ShouldBe(SecureLearn.Domain.Enums.GradeStatus.Draft);
        StoredFiles().ShouldHaveSingleItem();
    }
}
