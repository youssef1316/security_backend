using System.Net;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Grading;

/// <summary>Student submit (attempts, late flag, uploads), the student's own lists and downloads, completed and withdrawn students.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class SubmissionTests(TestDatabaseFixture database) : GradingTestBase(database)
{
    [DbFact]
    public async Task A_student_submits_attempt_after_attempt_and_sees_only_their_own_files()
    {
        var w = await NewWorldAsync();
        var first = PdfBytes("first");

        using var one = await SubmitAsync(w.Student, OfferingId, w.Assignment, "essay.pdf", first);
        using var two = await SubmitAsync(w.Student, OfferingId, w.Assignment, "essay-v2.pdf", PdfBytes("second"));

        one.StatusCode.ShouldBe(HttpStatusCode.Created, await one.Content.ReadAsStringAsync());
        two.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await JsonAsync(one);
        body.GetProperty("attemptNo").GetInt32().ShouldBe(1);
        body.GetProperty("isLate").GetBoolean().ShouldBeFalse();
        body.GetProperty("sha256").GetString().ShouldBe(Sha256Hex(first));
        body.GetProperty("originalFilename").GetString().ShouldBe("essay.pdf");
        body.GetProperty("assignmentId").GetGuid().ShouldBe(w.Assignment);
        (await JsonAsync(two)).GetProperty("attemptNo").GetInt32().ShouldBe(2);

        // Rows, files and audit: one each per submission; the audit row has the student as actor.
        var rows = await SubmissionsAsync();
        rows.Select(r => r.AttemptNo).ToArray().ShouldBe([1, 2]);
        rows.ShouldAllBe(r => r.StudentId == w.StudentId && r.StorageKey.StartsWith(OfferingId.ToString(), StringComparison.Ordinal));
        StoredFiles().Length.ShouldBe(2);
        var audit = await AuditRowsAsync(AuditActions.SubmissionCreate);
        audit.Length.ShouldBe(2);
        audit.ShouldAllBe(a => a.UserId == w.StudentId && a.EntityType == "submission");
        AuditValue(audit[1], "attemptNo").ShouldBe("2");

        // The list is newest first and carries neither the storage key nor any grade information.
        using var list = await w.Student.GetAsync("/api/student/submissions");
        var text = await list.Content.ReadAsStringAsync();
        text.ShouldNotContain("storageKey", Case.Insensitive);
        text.ShouldNotContain("grade", Case.Insensitive);
        text.ShouldNotContain("mark", Case.Insensitive);
        var page = System.Text.Json.JsonDocument.Parse(text).RootElement;
        page.GetProperty("totalCount").GetInt32().ShouldBe(2);
        page.GetProperty("items")[0].GetProperty("attemptNo").GetInt32().ShouldBe(2);

        // Download of the own file: exact bytes and the safe headers.
        using var download = await w.Student.GetAsync($"/api/student/submissions/{rows[0].Id}/download");
        download.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await download.Content.ReadAsByteArrayAsync()).ShouldBe(first);
        download.Content.Headers.ContentDisposition!.ToString().ShouldBe("attachment; filename=\"essay.pdf\"; filename*=UTF-8''essay.pdf");
        download.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        download.Headers.GetValues("Content-Security-Policy").ShouldBe(["sandbox"]);
        download.Content.Headers.ContentType!.MediaType.ShouldBe("application/pdf");
    }

    [DbFact]
    public async Task The_late_flag_comes_from_the_server_clock_and_the_due_date()
    {
        var now = Factory.Clock.UtcNow;
        var due = new DateTimeOffset(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero).AddMinutes(20);
        var w = await NewWorldAsync(due);

        await SubmitOkAsync(w.Student, OfferingId, w.Assignment, extra: "early");
        Factory.Clock.Advance(due - Factory.Clock.UtcNow); // exactly at the due date: still on time
        await SubmitOkAsync(w.Student, OfferingId, w.Assignment, extra: "on the dot");
        Factory.Clock.Advance(TimeSpan.FromSeconds(1)); // one second after: late
        await SubmitOkAsync(w.Student, OfferingId, w.Assignment, extra: "late");

        (await SubmissionsAsync()).Select(s => s.IsLate).ToArray().ShouldBe([false, false, true]);
        var items = (await GetOkAsync(w.Student, "/api/student/submissions")).GetProperty("items");
        items[0].GetProperty("isLate").GetBoolean().ShouldBeTrue(); // newest first
        (await AuditRowsAsync(AuditActions.SubmissionCreate)).Select(a => AuditValue(a, "isLate")).ToArray()
            .ShouldBe(["False", "False", "True"]);
    }

    [DbFact]
    public async Task Concurrent_submits_of_one_student_get_distinct_attempt_numbers()
    {
        var w = await NewWorldAsync();
        const int count = 8;

        // One client per request: each has its own cookie jar copy (the jar is not thread safe).
        var clients = Enumerable.Range(0, count).Select(_ => w.Student.CloneWithSameCookies(Factory)).ToArray();
        var responses = await Task.WhenAll(clients.Select((c, i) => SubmitAsync(c, OfferingId, w.Assignment, "essay.pdf", PdfBytes(i.ToString(System.Globalization.CultureInfo.InvariantCulture)))));

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.Created);
        (await SubmissionsAsync()).Select(s => s.AttemptNo).Order().ToArray().ShouldBe(Enumerable.Range(1, count).ToArray());
        StoredFiles().Length.ShouldBe(count);
        foreach (var response in responses)
        {
            response.Dispose();
        }

        foreach (var client in clients)
        {
            client.Dispose();
        }
    }

    [DbFact]
    public async Task Upload_rules_of_the_materials_apply_to_submissions_and_a_refusal_stores_nothing()
    {
        var w = await NewWorldAsync();

        using var disguised = await SubmitAsync(w.Student, OfferingId, w.Assignment, "x.pdf", ExeBytes());
        using var oversized = await SubmitAsync(w.Student, OfferingId, w.Assignment, "big.pdf", PdfBytes(new string('a', (int)TestMaxBytes)));
        using var noFile = await w.Student.SendContentAsync(
            HttpMethod.Post, $"/api/offerings/{OfferingId}/assignments/{w.Assignment}/submissions", Multipart(null, null));
        using var noCsrf = await SubmitAsync(w.Student, OfferingId, w.Assignment, "essay.pdf", PdfBytes(), withCsrf: false);

        disguised.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(disguised)).ShouldBe("upload.signature_mismatch");
        oversized.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        noFile.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(noFile)).ShouldBe("upload.file_required");
        noCsrf.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        (await SubmissionsAsync()).ShouldBeEmpty();
        StoredFiles().ShouldBeEmpty();
        StagedFiles().ShouldBeEmpty();
        var rejected = await AuditRowsAsync(AuditActions.UploadRejected);
        rejected.Length.ShouldBe(3);
        AuditValue(rejected[0], "purpose").ShouldBe("submission");
        (await AuditRowsAsync(AuditActions.SubmissionCreate)).ShouldBeEmpty();
    }

    [DbFact]
    public async Task An_assignment_of_another_offering_or_an_unknown_one_is_404_before_any_byte_is_stored()
    {
        var w = await NewWorldAsync();
        var (otherStaff, _) = await NewStaffAsync("ta.b@example.edu", RoleNames.TA, OfferingB);
        var assignmentB = await NewAssignmentAsync(otherStaff, OfferingB);
        // The student is enrolled on A and B, so only the assignment/offering mismatch can explain the 404.
        await EnrolOkAsync(w.StudentId, OfferingB);

        using var crossOffering = await SubmitAsync(w.Student, OfferingId, assignmentB, "essay.pdf", PdfBytes());
        using var unknown = await SubmitAsync(w.Student, OfferingId, Guid.NewGuid(), "essay.pdf", PdfBytes());
        using var correct = await SubmitAsync(w.Student, OfferingB, assignmentB, "essay.pdf", PdfBytes());

        crossOffering.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await CodeOf(crossOffering)).ShouldBe("assignment.not_found");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        correct.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await SubmissionsAsync()).ShouldHaveSingleItem().AssignmentId.ShouldBe(assignmentB);
        (await AuditRowsAsync(AuditActions.UploadRejected)).ShouldBeEmpty();
    }

    [DbFact]
    public async Task A_completed_student_cannot_submit_but_keeps_own_files_and_published_grades()
    {
        var w = await NewWorldAsync();
        var submission = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);
        await DraftOkAsync(w.Ta, OfferingId, submission, 64, "Solid work");
        await PublishOkAsync(w.Lecturer, OfferingId, submission);
        using var complete = await PatchStatusAsync(w.EnrolmentId, "completed");
        complete.StatusCode.ShouldBe(HttpStatusCode.OK, await complete.Content.ReadAsStringAsync());

        using var submitAgain = await SubmitAsync(w.Student, OfferingId, w.Assignment, "late.pdf", PdfBytes("again"));
        var grades = await StudentGradesAsync(w.Student);
        var submissions = await GetOkAsync(w.Student, "/api/student/submissions");
        using var download = await w.Student.GetAsync($"/api/student/submissions/{submission}/download");

        submitAgain.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await SubmissionsAsync()).ShouldHaveSingleItem();
        grades.GetProperty("totalCount").GetInt32().ShouldBe(1);
        grades.GetProperty("items")[0].GetProperty("mark").GetDecimal().ShouldBe(64m);
        grades.GetProperty("items")[0].GetProperty("feedback").GetString().ShouldBe("Solid work");
        submissions.GetProperty("totalCount").GetInt32().ShouldBe(1);
        download.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [DbFact]
    public async Task A_withdrawn_student_can_neither_submit_nor_see_anything()
    {
        var w = await NewWorldAsync();
        var submission = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);
        await DraftOkAsync(w.Ta, OfferingId, submission, 64);
        await PublishOkAsync(w.Lecturer, OfferingId, submission);
        (await StudentGradesAsync(w.Student)).GetProperty("totalCount").GetInt32().ShouldBe(1);
        using var withdraw = await PatchStatusAsync(w.EnrolmentId, "withdrawn");
        withdraw.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var submitAgain = await SubmitAsync(w.Student, OfferingId, w.Assignment, "again.pdf", PdfBytes("again"));
        using var download = await w.Student.GetAsync($"/api/student/submissions/{submission}/download");

        submitAgain.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        download.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await StudentGradesAsync(w.Student)).GetProperty("totalCount").GetInt32().ShouldBe(0);
        (await GetOkAsync(w.Student, "/api/student/submissions")).GetProperty("totalCount").GetInt32().ShouldBe(0);
    }

    [DbFact]
    public async Task Another_students_submission_is_404_and_never_listed()
    {
        var w = await NewWorldAsync();
        var (other, _, _) = await NewEnrolledStudentAsync("stu.two@example.edu", OfferingId);
        var mine = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);
        var theirs = await SubmitOkAsync(other, OfferingId, w.Assignment, extra: "other");

        using var steal = await other.GetAsync($"/api/student/submissions/{mine}/download");
        using var ownDownload = await other.GetAsync($"/api/student/submissions/{theirs}/download");
        using var staffRoute = await other.GetAsync($"/api/offerings/{OfferingId}/submissions/{mine}/download");
        var theirList = await GetOkAsync(other, "/api/student/submissions");

        steal.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        ownDownload.StatusCode.ShouldBe(HttpStatusCode.OK);
        staffRoute.StatusCode.ShouldBe(HttpStatusCode.Forbidden); // a student is linked but may not view other people's work
        theirList.GetProperty("totalCount").GetInt32().ShouldBe(1);
        theirList.GetProperty("items")[0].GetProperty("id").GetGuid().ShouldBe(theirs);

        // A student who is not enrolled on the offering at all: 404 on its routes.
        var (outsider, _) = await NewUserLoggedInAsync("stu.out@example.edu", RoleNames.Student);
        using var outsiderSubmit = await SubmitAsync(outsider, OfferingId, w.Assignment, "essay.pdf", PdfBytes("x"));
        outsiderSubmit.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
