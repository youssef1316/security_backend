using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Enums;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Grading;

/// <summary>"Publish all": refused while a latest submission is ungraded, and it announces to the whole course without any mark.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class PublishRulesTests(TestDatabaseFixture database) : GradingTestBase(database)
{
    [DbFact]
    public async Task Publish_all_is_409_while_any_submission_has_no_grade_and_nothing_changes()
    {
        var w = await NewWorldAsync();
        var (second, _, _) = await NewEnrolledStudentAsync("stu.two@example.edu", OfferingId);
        var s1 = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);
        await SubmitOkAsync(second, OfferingId, w.Assignment, extra: "two"); // never graded
        await DraftOkAsync(w.Ta, OfferingId, s1, 60);

        using var refused = await PublishAllAsync(w.Lecturer, OfferingId, w.Assignment);

        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeOf(refused)).ShouldBe("grade.ungraded_submissions");
        (await GradesAsync()).ShouldHaveSingleItem().Status.ShouldBe(GradeStatus.Draft);
        (await AuditRowsAsync(AuditActions.GradePublish)).ShouldBeEmpty();
        (await QueryAsync(db => db.Announcements.CountAsync())).ShouldBe(0);
        (await StudentGradesAsync(w.Student)).GetProperty("totalCount").GetInt32().ShouldBe(0);
    }

    [DbFact]
    public async Task Only_the_latest_attempt_of_a_student_has_to_be_graded()
    {
        var w = await NewWorldAsync();
        var first = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);
        var latest = await SubmitOkAsync(w.Student, OfferingId, w.Assignment, extra: "second try");
        await DraftOkAsync(w.Ta, OfferingId, first, 40); // the old attempt is graded, the latest is not

        using var blocked = await PublishAllAsync(w.Lecturer, OfferingId, w.Assignment);
        blocked.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        await DraftOkAsync(w.Ta, OfferingId, latest, 75);
        using var ok = await PublishAllAsync(w.Lecturer, OfferingId, w.Assignment);
        ok.StatusCode.ShouldBe(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
    }

    [DbFact]
    public async Task An_older_attempt_without_a_grade_does_not_block_when_the_latest_is_graded()
    {
        var w = await NewWorldAsync();
        await SubmitOkAsync(w.Student, OfferingId, w.Assignment); // attempt 1: never graded
        var latest = await SubmitOkAsync(w.Student, OfferingId, w.Assignment, extra: "second try");
        await DraftOkAsync(w.Ta, OfferingId, latest, 75);

        using var ok = await PublishAllAsync(w.Lecturer, OfferingId, w.Assignment);

        ok.StatusCode.ShouldBe(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
        (await JsonAsync(ok)).GetProperty("publishedCount").GetInt32().ShouldBe(1);
    }

    [DbFact]
    public async Task Publishing_adds_one_course_wide_announcement_that_holds_no_marks_and_every_student_sees_it()
    {
        var w = await NewWorldAsync();
        var (second, _, _) = await NewEnrolledStudentAsync("stu.two@example.edu", OfferingId);
        var s1 = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);
        var s2 = await SubmitOkAsync(second, OfferingId, w.Assignment, extra: "two");
        await DraftOkAsync(w.Ta, OfferingId, s1, 87.5m, "Brilliant secret feedback");
        await DraftOkAsync(w.Ta, OfferingId, s2, 12.25m, "Needs work");

        using var published = await PublishAllAsync(w.Lecturer, OfferingId, w.Assignment);
        published.StatusCode.ShouldBe(HttpStatusCode.OK, await published.Content.ReadAsStringAsync());

        var row = await QueryAsync(db => db.Announcements.AsNoTracking().SingleAsync());
        row.OfferingId.ShouldBe(OfferingId); // course-wide, not global
        row.AuthorId.ShouldBe(w.LecturerId);
        row.Title.ShouldBe("Grades published: Essay 1");
        row.Body.ShouldBe("Grades for Essay 1 have been published.");
        foreach (var leak in new[] { "87", "12.25", "Brilliant", "Needs work", "stu." })
        {
            (row.Title + row.Body).ShouldNotContain(leak);
        }

        foreach (var client in new[] { w.Student, second, w.Ta })
        {
            var list = await GetOkAsync(client, $"/api/offerings/{OfferingId}/announcements");
            list.GetProperty("totalCount").GetInt32().ShouldBe(1);
            list.GetProperty("items")[0].GetProperty("title").GetString().ShouldBe("Grades published: Essay 1");
        }

        // The announcement rides in the same save as the grades: one audit row for it, next to the two grade rows.
        var audit = (await AuditRowsAsync(AuditActions.AnnouncementCreate)).ShouldHaveSingleItem();
        audit.UserId.ShouldBe(w.LecturerId);
        audit.EntityId.ShouldBe(row.Id.ToString());
        JsonDocument.Parse(audit.NewValues!).RootElement.GetProperty("title").GetString().ShouldBe("Grades published: Essay 1");
        (await AuditRowsAsync(AuditActions.GradePublish)).Length.ShouldBe(2);
    }

    [DbFact]
    public async Task A_publish_with_nothing_to_publish_announces_nothing()
    {
        var w = await NewWorldAsync();

        using var none = await PublishAllAsync(w.Lecturer, OfferingId, w.Assignment);

        none.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await JsonAsync(none)).GetProperty("publishedCount").GetInt32().ShouldBe(0);
        (await QueryAsync(db => db.Announcements.CountAsync())).ShouldBe(0);
    }

    [DbFact]
    public async Task The_single_grade_publish_route_no_longer_exists()
    {
        var w = await NewWorldAsync();
        var submission = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);
        await DraftOkAsync(w.Ta, OfferingId, submission, 70);

        using var response = await w.Lecturer.PostAsync($"/api/offerings/{OfferingId}/submissions/{submission}/grade/publish");

        response.StatusCode.ShouldBeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
        (await GradesAsync()).ShouldHaveSingleItem().Status.ShouldBe(GradeStatus.Draft);
    }
}
