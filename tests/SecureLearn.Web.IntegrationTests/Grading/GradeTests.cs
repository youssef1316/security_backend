using System.Net;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Enums;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Grading;

/// <summary>The grade state machine over HTTP: draft (TA / Lecturer), publish (Lecturer), edit (Course Director, If-Match).</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class GradeTests(TestDatabaseFixture database) : GradingTestBase(database)
{
    [DbFact]
    public async Task A_draft_is_created_edited_audited_and_never_reaches_the_student()
    {
        var w = await NewWorldAsync();
        var submission = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);

        // The domain refuses what does not fit the assignment (max mark 100) or the column (2 decimals).
        using var tooHigh = await PutGradeAsync(w.Ta, OfferingId, submission, 100.01m);
        using var negative = await PutGradeAsync(w.Ta, OfferingId, submission, -1m);
        using var precision = await PutGradeAsync(w.Ta, OfferingId, submission, 70.123m);
        using var missing = await PutGradeAsync(w.Ta, OfferingId, submission, null);
        using var control = await PutGradeAsync(w.Ta, OfferingId, submission, 50m, "bad\u0001text");
        (await CodeOf(tooHigh)).ShouldBe("grade.mark_out_of_range");
        (await CodeOf(negative)).ShouldBe("grade.mark_out_of_range");
        (await CodeOf(precision)).ShouldBe("grade.mark_precision");
        tooHigh.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        missing.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        control.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await GradesAsync()).ShouldBeEmpty();

        using var created = await PutGradeAsync(w.Ta, OfferingId, submission, 70.5m, "Good start");
        created.StatusCode.ShouldBe(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var body = await JsonAsync(created);
        body.GetProperty("status").GetString().ShouldBe("draft");
        body.GetProperty("mark").GetDecimal().ShouldBe(70.5m);
        body.GetProperty("releasedAt").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        ETagOf(created).ShouldBe(body.GetProperty("etag").GetString()); // the header and the body carry the same version
        ETagOf(created).ShouldStartWith("\"");

        using var updated = await PutGradeAsync(w.Lecturer, OfferingId, submission, 80m, "Better");
        updated.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await JsonAsync(updated)).GetProperty("id").GetGuid().ShouldBe(body.GetProperty("id").GetGuid());
        ETagOf(updated).ShouldNotBe(ETagOf(created)); // every save changes the version

        // Draft rows: one grade, still a draft, no publisher; audit has create + update with the old and the new mark.
        var grade = (await GradesAsync()).ShouldHaveSingleItem();
        grade.Status.ShouldBe(GradeStatus.Draft);
        grade.PublishedBy.ShouldBeNull();
        grade.Mark.ShouldBe(80m);
        (await AuditRowsAsync(AuditActions.GradeCreate)).ShouldHaveSingleItem().UserId.ShouldBe(w.TaId);
        var update = (await AuditRowsAsync(AuditActions.GradeUpdate)).ShouldHaveSingleItem();
        update.UserId.ShouldBe(w.LecturerId);
        OldMark(update).ShouldBe(70.5m);
        NewMark(update).ShouldBe(80m);

        // Staff see the draft with its ETag; the student sees nothing, neither in grades nor in their submissions.
        var staff = await GetOkAsync(w.Ta, $"/api/offerings/{OfferingId}/assignments/{w.Assignment}/submissions");
        var item = staff.GetProperty("items")[0];
        item.GetProperty("grade").GetProperty("status").GetString().ShouldBe("draft");
        item.GetProperty("grade").GetProperty("etag").GetString().ShouldBe(ETagOf(updated));
        (await StudentGradesAsync(w.Student)).GetProperty("totalCount").GetInt32().ShouldBe(0);
        using var studentSubmissions = await w.Student.GetAsync("/api/student/submissions");
        var text = await studentSubmissions.Content.ReadAsStringAsync();
        text.ShouldNotContain("Better");
        text.ShouldNotContain("draft", Case.Insensitive);
        text.ShouldNotContain("grade", Case.Insensitive);

        // A student cannot grade, not even their own work.
        using var selfGrade = await PutGradeAsync(w.Student, OfferingId, submission, 100m);
        selfGrade.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await GradesAsync()).ShouldHaveSingleItem().Mark.ShouldBe(80m);
    }

    [DbFact]
    public async Task Only_a_lecturer_publishes_and_a_published_grade_is_locked_for_ta_and_lecturer()
    {
        var w = await NewWorldAsync();
        var submission = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);
        await DraftOkAsync(w.Ta, OfferingId, submission, 70, "Fine");

        using var taPublish = await PublishAllAsync(w.Ta, OfferingId, w.Assignment);
        using var cdPublish = await PublishAllAsync(Director, OfferingId, w.Assignment);
        using var studentPublish = await PublishAllAsync(w.Student, OfferingId, w.Assignment);
        taPublish.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        cdPublish.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        studentPublish.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await GradesAsync()).ShouldHaveSingleItem().Status.ShouldBe(GradeStatus.Draft);
        (await StudentGradesAsync(w.Student)).GetProperty("totalCount").GetInt32().ShouldBe(0);

        // The single-grade publish route is gone: there is no way to publish one grade on its own.
        using var single = await w.Lecturer.PostAsync($"/api/offerings/{OfferingId}/submissions/{submission}/grade/publish");
        single.StatusCode.ShouldBeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
        (await GradesAsync()).ShouldHaveSingleItem().Status.ShouldBe(GradeStatus.Draft);

        using var published = await PublishAllAsync(w.Lecturer, OfferingId, w.Assignment);
        published.StatusCode.ShouldBe(HttpStatusCode.OK, await published.Content.ReadAsStringAsync());
        (await JsonAsync(published)).GetProperty("publishedCount").GetInt32().ShouldBe(1);

        var grade = (await GradesAsync()).ShouldHaveSingleItem();
        grade.Status.ShouldBe(GradeStatus.Published);
        grade.PublishedBy.ShouldBe(w.LecturerId);
        grade.ReleasedAt.ShouldNotBeNull();
        var audit = (await AuditRowsAsync(AuditActions.GradePublish)).ShouldHaveSingleItem();
        audit.UserId.ShouldBe(w.LecturerId);
        audit.OldValues!.ShouldContain("draft");
        audit.NewValues!.ShouldContain("published");

        // The student now sees the grade, with the assignment's maximum, and no internal fields.
        var grades = await StudentGradesAsync(w.Student);
        grades.GetProperty("totalCount").GetInt32().ShouldBe(1);
        var item = grades.GetProperty("items")[0];
        item.GetProperty("mark").GetDecimal().ShouldBe(70m);
        item.GetProperty("maxMark").GetDecimal().ShouldBe(100m);
        item.GetProperty("feedback").GetString().ShouldBe("Fine");
        item.GetProperty("attemptNo").GetInt32().ShouldBe(1);
        item.GetProperty("assignmentTitle").GetString().ShouldBe("Essay 1");
        item.TryGetProperty("status", out _).ShouldBeFalse();
        item.TryGetProperty("gradedBy", out _).ShouldBeFalse();
        item.TryGetProperty("etag", out _).ShouldBeFalse();

        // Published = locked for the people who draft. Publishing again publishes nothing (0). Nothing changed, nothing more audited.
        using var again = await PublishAllAsync(w.Lecturer, OfferingId, w.Assignment);
        using var taEdit = await PutGradeAsync(w.Ta, OfferingId, submission, 99m);
        using var lecturerEdit = await PutGradeAsync(w.Lecturer, OfferingId, submission, 99m);
        (await JsonAsync(again)).GetProperty("publishedCount").GetInt32().ShouldBe(0);
        taEdit.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        lecturerEdit.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeOf(taEdit)).ShouldBe("grade.published_locked");
        (await GradesAsync()).ShouldHaveSingleItem().Mark.ShouldBe(70m);
        (await AuditRowsAsync(AuditActions.GradeUpdate)).ShouldBeEmpty();
        (await AuditRowsAsync(AuditActions.GradePublish)).ShouldHaveSingleItem();
    }

    [DbFact]
    public async Task The_course_director_edits_a_published_grade_with_if_match_and_it_is_audited_old_and_new()
    {
        var w = await NewWorldAsync();
        var submission = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);
        // These two live on a second assignment that is never published (publishing is per assignment and needs every grade).
        var other = await NewAssignmentAsync(w.Ta, OfferingId);
        var draftOnly = await SubmitOkAsync(w.Student, OfferingId, other, extra: "draft only");
        var noGrade = await SubmitOkAsync(w.Student, OfferingId, other, extra: "no grade");
        await DraftOkAsync(w.Ta, OfferingId, submission, 70, "ok");
        var draftTag = await DraftOkAsync(w.Ta, OfferingId, draftOnly, 40);
        var tag = await PublishOkAsync(w.Lecturer, OfferingId, submission);
        var body = new { mark = 85m, feedback = "Remarked" };
        var stale = $"\"{uint.Parse(tag.Trim('"'), System.Globalization.CultureInfo.InvariantCulture) + 1000}\"";

        // Preconditions: missing = 428, not an ETag = 400, wrong version = 409. Nothing is written.
        using var missing = await PatchGradeAsync(Director, OfferingId, submission, null, body);
        using var garbage = await PatchGradeAsync(Director, OfferingId, submission, "abc", body);
        using var star = await PatchGradeAsync(Director, OfferingId, submission, "*", body);
        using var weak = await PatchGradeAsync(Director, OfferingId, submission, "W/" + tag, body);
        using var old = await PatchGradeAsync(Director, OfferingId, submission, stale, body);
        missing.StatusCode.ShouldBe(HttpStatusCode.PreconditionRequired);
        (await CodeOf(missing)).ShouldBe("grade.if_match_required");
        garbage.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        star.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        weak.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        old.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeOf(old)).ShouldBe("grade.version_conflict");
        (await GradesAsync()).Single(g => g.SubmissionId == submission).Mark.ShouldBe(70m);

        // Body rules with a valid precondition.
        using var empty = await PatchGradeAsync(Director, OfferingId, submission, tag, new { });
        using var outOfRange = await PatchGradeAsync(Director, OfferingId, submission, tag, new { mark = 100.5m });
        empty.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(outOfRange)).ShouldBe("grade.mark_out_of_range");

        // The edit: new mark and feedback, a NEW ETag, still published, released date unchanged.
        using var edited = await PatchGradeAsync(Director, OfferingId, submission, tag, body);
        edited.StatusCode.ShouldBe(HttpStatusCode.OK, await edited.Content.ReadAsStringAsync());
        var editedBody = await JsonAsync(edited);
        editedBody.GetProperty("mark").GetDecimal().ShouldBe(85m);
        editedBody.GetProperty("status").GetString().ShouldBe("published");
        var newTag = ETagOf(edited);
        newTag.ShouldNotBe(tag);

        // The old ETag is now stale; the new one works, and a feedback-only change keeps the mark.
        using var reuse = await PatchGradeAsync(Director, OfferingId, submission, tag, new { mark = 90m });
        reuse.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        using var feedbackOnly = await PatchGradeAsync(Director, OfferingId, submission, newTag, new { feedback = "Final words" });
        feedbackOnly.StatusCode.ShouldBe(HttpStatusCode.OK);
        var final = await JsonAsync(feedbackOnly);
        final.GetProperty("mark").GetDecimal().ShouldBe(85m);
        final.GetProperty("feedback").GetString().ShouldBe("Final words");

        // The student sees the edit. The audit row of the first edit holds the old AND the new values, with the director as actor.
        var item = (await StudentGradesAsync(w.Student)).GetProperty("items")[0];
        item.GetProperty("mark").GetDecimal().ShouldBe(85m);
        item.GetProperty("feedback").GetString().ShouldBe("Final words");
        var updates = await AuditRowsAsync(AuditActions.GradeUpdate);
        updates.Length.ShouldBe(2);
        updates[0].UserId.ShouldBe(DirectorId);
        OldMark(updates[0]).ShouldBe(70m);
        NewMark(updates[0]).ShouldBe(85m);
        updates[0].OldValues!.ShouldContain("ok");
        updates[0].NewValues!.ShouldContain("Remarked");
        updates[0].EntityType.ShouldBe("grade");

        // The director does not grade drafts or ungraded work; TA, Lecturer and Student cannot use the route at all.
        using var onDraft = await PatchGradeAsync(Director, OfferingId, draftOnly, draftTag, new { mark = 45m });
        using var onNothing = await PatchGradeAsync(Director, OfferingId, noGrade, newTag, new { mark = 45m });
        using var byTa = await PatchGradeAsync(w.Ta, OfferingId, submission, newTag, new { mark = 1m });
        using var byLecturer = await PatchGradeAsync(w.Lecturer, OfferingId, submission, newTag, new { mark = 1m });
        using var byStudent = await PatchGradeAsync(w.Student, OfferingId, submission, newTag, new { mark = 100m });
        onDraft.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeOf(onDraft)).ShouldBe("grade.not_published");
        onNothing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        byTa.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        byLecturer.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        byStudent.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await GradesAsync()).Single(g => g.SubmissionId == submission).Mark.ShouldBe(85m);
    }

    [DbFact]
    public async Task Two_edits_with_the_same_etag_at_the_same_time_leave_exactly_one_winner()
    {
        var w = await NewWorldAsync();
        var submission = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);
        await DraftOkAsync(w.Ta, OfferingId, submission, 50);
        var tag = await PublishOkAsync(w.Lecturer, OfferingId, submission);

        using var a = Director.CloneWithSameCookies(Factory);
        using var b = Director.CloneWithSameCookies(Factory);
        var responses = await Task.WhenAll(
            PatchGradeAsync(a, OfferingId, submission, tag, new { mark = 60m }),
            PatchGradeAsync(b, OfferingId, submission, tag, new { mark = 70m }));

        responses.Count(r => r.StatusCode == HttpStatusCode.OK).ShouldBe(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(1);
        (await AuditRowsAsync(AuditActions.GradeUpdate)).ShouldHaveSingleItem();
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }
}
