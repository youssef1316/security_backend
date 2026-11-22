using System.Net;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Grading;

/// <summary>What TA, Lecturer and Course Director see of the submissions, and the IDOR rules between offerings.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class StaffSubmissionTests(TestDatabaseFixture database) : GradingTestBase(database)
{
    [DbFact]
    public async Task Staff_list_the_submissions_with_their_grades_and_download_the_files_safely()
    {
        var w = await NewWorldAsync();
        var (other, otherId, _) = await NewEnrolledStudentAsync("stu.two@example.edu", OfferingId);
        var bytes = PdfBytes("the essay");
        using var upload = await SubmitAsync(w.Student, OfferingId, w.Assignment, "My Essay.pdf", bytes);
        var first = (await JsonAsync(upload)).GetProperty("id").GetGuid();
        await SubmitOkAsync(w.Student, OfferingId, w.Assignment, extra: "attempt two");
        await SubmitOkAsync(other, OfferingId, w.Assignment, extra: "other student");
        await DraftOkAsync(w.Ta, OfferingId, first, 55, "Needs work");

        foreach (var staff in new[] { w.Ta, w.Lecturer, Director })
        {
            using var response = await StaffListAsync(staff, OfferingId, w.Assignment);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var text = await response.Content.ReadAsStringAsync();
            text.ShouldNotContain("storageKey", Case.Insensitive);
            var page = System.Text.Json.JsonDocument.Parse(text).RootElement;
            page.GetProperty("totalCount").GetInt32().ShouldBe(3);
            var items = page.GetProperty("items").EnumerateArray().ToArray();
            items.Count(i => i.GetProperty("studentId").GetGuid() == otherId).ShouldBe(1);
            var mine = items.Where(i => i.GetProperty("studentId").GetGuid() == w.StudentId).ToArray();
            mine.Select(i => i.GetProperty("attemptNo").GetInt32()).ToArray().ShouldBe([1, 2]); // by attempt within a student
            mine[0].GetProperty("studentName").GetString().ShouldBe("Stu Dent");
            mine[0].GetProperty("grade").GetProperty("mark").GetDecimal().ShouldBe(55m); // a draft is visible to staff
            mine[1].GetProperty("grade").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        }

        // Paging: size 2 of 3.
        var paged = await JsonAsync(await StaffListAsync(w.Ta, OfferingId, w.Assignment, "?page=1&pageSize=2"));
        paged.GetProperty("items").GetArrayLength().ShouldBe(2);
        paged.GetProperty("totalCount").GetInt32().ShouldBe(3);
        using var tooBig = await StaffListAsync(w.Ta, OfferingId, w.Assignment, "?pageSize=101");
        tooBig.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        foreach (var staff in new[] { w.Ta, w.Lecturer, Director })
        {
            using var download = await staff.GetAsync($"/api/offerings/{OfferingId}/submissions/{first}/download");
            download.StatusCode.ShouldBe(HttpStatusCode.OK);
            (await download.Content.ReadAsByteArrayAsync()).ShouldBe(bytes);
            download.Content.Headers.ContentDisposition!.ToString().ShouldBe("attachment; filename=\"My Essay.pdf\"; filename*=UTF-8''My%20Essay.pdf");
            download.Content.Headers.ContentType!.MediaType.ShouldBe("application/pdf");
            download.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
            download.Headers.GetValues("Content-Security-Policy").ShouldBe(["sandbox"]);
        }
    }

    [DbFact]
    public async Task A_ta_of_offering_a_cannot_reach_offering_b_and_ids_never_cross_offerings()
    {
        var w = await NewWorldAsync();
        var (staffB, _) = await NewStaffAsync("ta.b@example.edu", RoleNames.TA, OfferingB);
        var (lecturerB, _) = await NewStaffAsync("lecturer.b@example.edu", RoleNames.Lecturer, OfferingB);
        var (studentB, _, _) = await NewEnrolledStudentAsync("stu.b@example.edu", OfferingB);
        var assignmentB = await NewAssignmentAsync(staffB, OfferingB);
        var submissionB = await SubmitOkAsync(studentB, OfferingB, assignmentB, extra: "b");
        var submissionA = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);
        await DraftOkAsync(staffB, OfferingB, submissionB, 50);

        // A TA of A on offering B: not linked, so 404 on every route (and the same body as a missing thing).
        var routes = new (HttpMethod Method, string Url)[]
        {
            (HttpMethod.Get, $"/api/offerings/{OfferingB}/assignments/{assignmentB}/submissions"),
            (HttpMethod.Get, $"/api/offerings/{OfferingB}/submissions/{submissionB}/download"),
            (HttpMethod.Put, $"/api/offerings/{OfferingB}/submissions/{submissionB}/grade"),
        };
        foreach (var (method, url) in routes)
        {
            using var response = await w.Ta.SendAsync(method, url, method == HttpMethod.Put ? new { mark = 1m } : null);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, $"{method} {url}");
        }

        // B's ids under A's route (a TA of A, a Lecturer of A): the submission is not in offering A, so 404.
        using var download = await w.Ta.GetAsync($"/api/offerings/{OfferingId}/submissions/{submissionB}/download");
        using var put = await PutGradeAsync(w.Ta, OfferingId, submissionB, 1m);
        using var publish = await PublishAsync(w.Lecturer, OfferingId, submissionB);
        using var list = await StaffListAsync(w.Ta, OfferingId, assignmentB);
        using var patch = await PatchGradeAsync(Director, OfferingId, submissionB, "\"1\"", new { mark = 1m });
        download.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        put.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        publish.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        list.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        patch.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // And the other way: B's staff cannot publish A's submission by pairing it with B.
        using var reverse = await PublishAsync(lecturerB, OfferingB, submissionA);
        reverse.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // The draft of B is untouched and A has no grade.
        (await GradesAsync()).ShouldHaveSingleItem().Mark.ShouldBe(50m);
    }

    [DbFact]
    public async Task The_course_director_can_view_and_edit_but_not_publish_view_materials_or_upload()
    {
        var w = await NewWorldAsync();
        var materialId = await UploadPdfOkAsync(w.Ta, OfferingId);
        var submission = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);
        await DraftOkAsync(w.Ta, OfferingId, submission, 60);

        // What the director may NOT do (SoD): publish, drafts, materials, uploads, assignments, submitting, student routes.
        var denied = new List<(string Name, HttpResponseMessage Response)>
        {
            ("publish", await PublishAsync(Director, OfferingId, submission)),
            ("bulk publish", await PublishAllAsync(Director, OfferingId, w.Assignment)),
            ("draft", await PutGradeAsync(Director, OfferingId, submission, 99m)),
            ("materials", await Director.GetAsync($"/api/offerings/{OfferingId}/materials")),
            ("material download", await Director.GetAsync($"/api/offerings/{OfferingId}/materials/{materialId}/download")),
            ("upload", await UploadAsync(Director, OfferingId, "x.pdf", PdfBytes())),
            ("submit", await SubmitAsync(Director, OfferingId, w.Assignment, "x.pdf", PdfBytes())),
            ("student grades", await Director.GetAsync("/api/student/grades")),
            ("student submissions", await Director.GetAsync("/api/student/submissions")),
        };
        foreach (var (name, response) in denied)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, name);
            response.Dispose();
        }

        (await GradesAsync()).ShouldHaveSingleItem().Mark.ShouldBe(60m);
        (await SubmissionsAsync()).ShouldHaveSingleItem();

        // What TA and Lecturer may not do with the student routes or the director's edit.
        using var taSubmit = await SubmitAsync(w.Ta, OfferingId, w.Assignment, "x.pdf", PdfBytes());
        using var lecturerGrades = await w.Lecturer.GetAsync("/api/student/grades");
        taSubmit.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        lecturerGrades.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // What the director may do: view submissions and, once published, edit.
        using var list = await StaffListAsync(Director, OfferingId, w.Assignment);
        list.StatusCode.ShouldBe(HttpStatusCode.OK);
        var tag = await PublishOkAsync(w.Lecturer, OfferingId, submission);
        using var edit = await PatchGradeAsync(Director, OfferingId, submission, tag, new { mark = 61m });
        edit.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [DbFact]
    public async Task A_director_of_another_offering_gets_404_on_the_submission_routes()
    {
        var w = await NewWorldAsync();
        var submission = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);
        await DraftOkAsync(w.Ta, OfferingId, submission, 60);
        var tag = await PublishOkAsync(w.Lecturer, OfferingId, submission);
        var (otherDirector, _) = await NewDirectorAsync("director.two@example.edu");
        var course = await CreateCourseAsync(otherDirector, "CS777");
        var otherOffering = await CreateOfferingAsync(otherDirector, course);

        using var list = await StaffListAsync(otherDirector, OfferingId, w.Assignment);
        using var download = await otherDirector.GetAsync($"/api/offerings/{OfferingId}/submissions/{submission}/download");
        using var edit = await PatchGradeAsync(otherDirector, OfferingId, submission, tag, new { mark = 1m });
        using var viaOwn = await PatchGradeAsync(otherDirector, otherOffering, submission, tag, new { mark = 1m });

        list.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        download.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        edit.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        viaOwn.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await GradesAsync()).ShouldHaveSingleItem().Mark.ShouldBe(60m);
    }
}
