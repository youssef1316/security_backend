using System.Net;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Grading;

/// <summary>Bulk publish: Lecturer only, every draft of the assignment, one audit row per grade.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class BulkPublishTests(TestDatabaseFixture database) : GradingTestBase(database)
{
    [DbFact]
    public async Task A_lecturer_publishes_all_drafts_of_an_assignment_at_once_and_each_is_audited()
    {
        var w = await NewWorldAsync();
        var (second, _, _) = await NewEnrolledStudentAsync("stu.two@example.edu", OfferingId);
        var (third, _, _) = await NewEnrolledStudentAsync("stu.three@example.edu", OfferingId);
        var s1 = await SubmitOkAsync(w.Student, OfferingId, w.Assignment);
        var s2 = await SubmitOkAsync(second, OfferingId, w.Assignment, extra: "two");
        var s3 = await SubmitOkAsync(third, OfferingId, w.Assignment, extra: "three");
        await DraftOkAsync(w.Ta, OfferingId, s1, 60);
        await DraftOkAsync(w.Ta, OfferingId, s2, 70);

        using var byTa = await PublishAllAsync(w.Ta, OfferingId, w.Assignment);
        using var byDirector = await PublishAllAsync(Director, OfferingId, w.Assignment);
        using var byStudent = await PublishAllAsync(w.Student, OfferingId, w.Assignment);
        byTa.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        byDirector.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        byStudent.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await StudentGradesAsync(w.Student)).GetProperty("totalCount").GetInt32().ShouldBe(0);
        (await AuditRowsAsync(AuditActions.GradePublish)).ShouldBeEmpty();

        using var all = await PublishAllAsync(w.Lecturer, OfferingId, w.Assignment);
        all.StatusCode.ShouldBe(HttpStatusCode.OK, await all.Content.ReadAsStringAsync());
        var result = await JsonAsync(all);
        result.GetProperty("publishedCount").GetInt32().ShouldBe(2);
        result.GetProperty("submissionIds").EnumerateArray().Select(e => e.GetGuid()).Order().ToArray().ShouldBe(new[] { s1, s2 }.Order().ToArray());

        var audit = await AuditRowsAsync(AuditActions.GradePublish);
        audit.Length.ShouldBe(2);
        audit.Select(a => a.EntityId).Distinct().Count().ShouldBe(2);
        audit.ShouldAllBe(a => a.UserId == w.LecturerId);
        (await StudentGradesAsync(w.Student)).GetProperty("totalCount").GetInt32().ShouldBe(1);
        (await StudentGradesAsync(second)).GetProperty("totalCount").GetInt32().ShouldBe(1);
        (await StudentGradesAsync(third)).GetProperty("totalCount").GetInt32().ShouldBe(0); // never graded, so nothing to release

        // Again: nothing left to publish (0, not an error). A late draft is picked up by the next run only.
        using var repeat = await PublishAllAsync(w.Lecturer, OfferingId, w.Assignment);
        (await JsonAsync(repeat)).GetProperty("publishedCount").GetInt32().ShouldBe(0);
        (await AuditRowsAsync(AuditActions.GradePublish)).Length.ShouldBe(2);
        await DraftOkAsync(w.Ta, OfferingId, s3, 80);
        using var next = await PublishAllAsync(w.Lecturer, OfferingId, w.Assignment);
        (await JsonAsync(next)).GetProperty("publishedCount").GetInt32().ShouldBe(1);
        (await StudentGradesAsync(third)).GetProperty("totalCount").GetInt32().ShouldBe(1);
    }

    [DbFact]
    public async Task Bulk_publish_of_an_unknown_assignment_or_one_of_another_offering_is_404()
    {
        var w = await NewWorldAsync();
        var (staffB, _) = await NewStaffAsync("ta.b@example.edu", RoleNames.TA, OfferingB);
        var assignmentB = await NewAssignmentAsync(staffB, OfferingB);

        using var unknown = await PublishAllAsync(w.Lecturer, OfferingId, Guid.NewGuid());
        using var crossOffering = await PublishAllAsync(w.Lecturer, OfferingId, assignmentB);

        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        crossOffering.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
