using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Enums;
using SecureLearn.Web.Background;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Grading;

/// <summary>
/// Automatic completion: semester over + weights total 100 + every graded assignment published + total at or above the passing
/// grade. Two triggers: the "publish all" request and the daily background job (run by hand here: the host switches it off).
/// The end date is moved with a direct update (the calculated dates are in the past or future of the REAL clock otherwise).
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class AutoCompletionTests(TestDatabaseFixture database) : GradingTestBase(database)
{
    private sealed record Cohort(
        ApiClient Ta, ApiClient Lecturer, ApiClient Strong, Guid StrongEnrolment, ApiClient Weak, Guid WeakEnrolment,
        Guid Essay, Guid Exam, Guid StrongEssay, Guid StrongExam, Guid WeakEssay, Guid WeakExam);

    private DateOnly Today => DateOnly.FromDateTime(Factory.Clock.UtcNow.UtcDateTime);

    private async Task SetEndDateAsync(DateOnly end) =>
        await QueryAsync(db => db.CourseOfferings.Where(o => o.Id == OfferingId).ExecuteUpdateAsync(s => s.SetProperty(o => o.EndDate, end)));

    private async Task SetPassingGradeAsync(decimal value) =>
        await QueryAsync(db => db.CourseOfferings.Where(o => o.Id == OfferingId).ExecuteUpdateAsync(s => s.SetProperty(o => o.PassingGrade, value)));

    private async Task<Guid> NewGradedAssignmentAsync(ApiClient staff, string title, decimal weight, decimal maxMark = 100m)
    {
        using var response = await staff.PostAsync($"/api/offerings/{OfferingId}/assignments", new
        {
            title,
            dueAt = Factory.Clock.UtcNow.AddDays(3).ToString("O"),
            maxMark,
            isGraded = true,
            weightPercent = weight,
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await JsonAsync(response)).GetProperty("id").GetGuid();
    }

    // Essay 40% + Exam 60%. Strong: 100 and 80 = 40 + 48 = 88. Weak: 20 and 30 = 8 + 18 = 26. Everything is graded as a draft, nothing is published yet.
    private async Task<Cohort> NewCohortAsync()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (lecturer, _) = await NewStaffAsync("lect.one@example.edu", RoleNames.Lecturer, OfferingId);
        var (strong, _, strongEnrolments) = await NewEnrolledStudentAsync("strong@example.edu", OfferingId);
        var (weak, _, weakEnrolments) = await NewEnrolledStudentAsync("weak@example.edu", OfferingId);
        var essay = await NewGradedAssignmentAsync(ta, "Essay", 40m);
        var exam = await NewGradedAssignmentAsync(ta, "Exam", 60m);

        var strongEssay = await SubmitOkAsync(strong, OfferingId, essay, extra: "se");
        var strongExam = await SubmitOkAsync(strong, OfferingId, exam, extra: "sx");
        var weakEssay = await SubmitOkAsync(weak, OfferingId, essay, extra: "we");
        var weakExam = await SubmitOkAsync(weak, OfferingId, exam, extra: "wx");
        await DraftOkAsync(ta, OfferingId, strongEssay, 100);
        await DraftOkAsync(ta, OfferingId, strongExam, 80);
        await DraftOkAsync(ta, OfferingId, weakEssay, 20);
        await DraftOkAsync(ta, OfferingId, weakExam, 30);
        return new Cohort(ta, lecturer, strong, strongEnrolments[0], weak, weakEnrolments[0], essay, exam, strongEssay, strongExam, weakEssay, weakExam);
    }

    private async Task PublishAssignmentAsync(Cohort c, Guid assignment)
    {
        using var response = await PublishAllAsync(c.Lecturer, OfferingId, assignment);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private async Task RunDailyJobAsync()
    {
        var job = Factory.Services.GetServices<IHostedService>().OfType<CompletionBackgroundService>().Single();
        await job.RunOnceAsync(CancellationToken.None);
    }

    private Task<EnrolmentStatus> StatusOfAsync(Guid enrolment) =>
        QueryAsync(db => db.Enrolments.AsNoTracking().Where(e => e.Id == enrolment).Select(e => e.Status).SingleAsync());

    [DbFact]
    public async Task Nobody_completes_before_the_end_date_even_with_everything_published_and_the_daily_job_completes_the_passer_after_it()
    {
        var c = await NewCohortAsync();
        await SetEndDateAsync(Today.AddDays(1)); // still running
        await PublishAssignmentAsync(c, c.Essay);
        await PublishAssignmentAsync(c, c.Exam);

        await RunDailyJobAsync();
        (await StatusOfAsync(c.StrongEnrolment)).ShouldBe(EnrolmentStatus.Active);
        (await StatusOfAsync(c.WeakEnrolment)).ShouldBe(EnrolmentStatus.Active);
        (await AuditRowsAsync(AuditActions.EnrolmentAutoComplete)).ShouldBeEmpty();

        await SetEndDateAsync(Today.AddDays(-1)); // the semester is over: only the daily job notices (nothing is published now)
        await RunDailyJobAsync();

        (await StatusOfAsync(c.StrongEnrolment)).ShouldBe(EnrolmentStatus.Completed); // 88 >= 50
        (await StatusOfAsync(c.WeakEnrolment)).ShouldBe(EnrolmentStatus.Active);      // 26 < 50: stays active, no "failed" state
        var audit = (await AuditRowsAsync(AuditActions.EnrolmentAutoComplete)).ShouldHaveSingleItem();
        audit.UserId.ShouldBeNull();                                  // the system did it
        audit.EntityType.ShouldBe("enrolment");
        audit.EntityId.ShouldBe(c.StrongEnrolment.ToString());
        audit.OldValues!.ShouldContain("active");
        audit.NewValues!.ShouldContain("completed");

        // Idempotent: a second run changes and audits nothing more.
        await RunDailyJobAsync();
        (await AuditRowsAsync(AuditActions.EnrolmentAutoComplete)).ShouldHaveSingleItem();
    }

    [DbFact]
    public async Task The_last_publish_after_the_end_date_completes_at_once_not_before_everything_is_published()
    {
        var c = await NewCohortAsync();
        await SetEndDateAsync(Today.AddDays(-1));

        await PublishAssignmentAsync(c, c.Essay);
        (await StatusOfAsync(c.StrongEnrolment)).ShouldBe(EnrolmentStatus.Active); // the exam is still unpublished

        await PublishAssignmentAsync(c, c.Exam);
        (await StatusOfAsync(c.StrongEnrolment)).ShouldBe(EnrolmentStatus.Completed);
        (await StatusOfAsync(c.WeakEnrolment)).ShouldBe(EnrolmentStatus.Active);
    }

    [DbFact]
    public async Task A_completed_student_is_read_only_and_the_student_offering_list_says_so()
    {
        var c = await NewCohortAsync();
        await SetEndDateAsync(Today.AddDays(-1));
        await PublishAssignmentAsync(c, c.Essay);
        await PublishAssignmentAsync(c, c.Exam);

        var offerings = await GetOkAsync(c.Strong, "/api/student/offerings");
        var item = offerings.GetProperty("items")[0];
        item.GetProperty("enrolmentStatus").GetString().ShouldBe("completed");
        item.GetProperty("readOnly").GetBoolean().ShouldBeTrue();
        item.GetProperty("passingGrade").GetDecimal().ShouldBe(50m);
        item.GetProperty("weekCount").GetInt32().ShouldBe(12);
        item.GetProperty("weeks").GetArrayLength().ShouldBe(12);
        using var submitAgain = await SubmitAsync(c.Strong, OfferingId, c.Essay, "again.pdf", PdfBytes("again"));
        submitAgain.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await StudentGradesAsync(c.Strong)).GetProperty("totalCount").GetInt32().ShouldBe(2); // published grades stay visible
    }

    [DbFact]
    public async Task Nobody_completes_unless_the_graded_weights_total_exactly_100()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (lecturer, _) = await NewStaffAsync("lect.one@example.edu", RoleNames.Lecturer, OfferingId);
        var (student, _, enrolments) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);
        var only = await NewGradedAssignmentAsync(ta, "Only", 90m); // 90%, not 100%
        var submission = await SubmitOkAsync(student, OfferingId, only);
        await DraftOkAsync(ta, OfferingId, submission, 100);
        await SetEndDateAsync(Today.AddDays(-1));

        using var publish = await PublishAllAsync(lecturer, OfferingId, only);
        publish.StatusCode.ShouldBe(HttpStatusCode.OK);
        await RunDailyJobAsync();

        (await StatusOfAsync(enrolments[0])).ShouldBe(EnrolmentStatus.Active);
    }

    [DbFact]
    public async Task A_total_exactly_at_the_passing_grade_passes_and_one_hundredth_below_does_not()
    {
        var c = await NewCohortAsync();
        await SetEndDateAsync(Today.AddDays(-1));
        await SetPassingGradeAsync(88.01m); // strong has exactly 88.00
        await PublishAssignmentAsync(c, c.Essay);
        await PublishAssignmentAsync(c, c.Exam);
        (await StatusOfAsync(c.StrongEnrolment)).ShouldBe(EnrolmentStatus.Active);

        await SetPassingGradeAsync(88m);
        await RunDailyJobAsync();

        (await StatusOfAsync(c.StrongEnrolment)).ShouldBe(EnrolmentStatus.Completed);
    }

    [DbFact]
    public async Task A_missing_submission_counts_as_zero_and_ungraded_assignments_never_count()
    {
        var c = await NewCohortAsync();
        var (late, _, lateEnrolments) = await NewEnrolledStudentAsync("late@example.edu", OfferingId); // submitted nothing at all
        using var quiz = await c.Ta.PostAsync($"/api/offerings/{OfferingId}/assignments", new
        {
            title = "Optional quiz",
            dueAt = Factory.Clock.UtcNow.AddDays(3).ToString("O"),
            maxMark = 10,
        });
        var quizId = (await JsonAsync(quiz)).GetProperty("id").GetGuid();
        var quizSubmission = await SubmitOkAsync(late, OfferingId, quizId); // ungraded: no grade, never blocks
        await SetEndDateAsync(Today.AddDays(-1));
        await SetPassingGradeAsync(0m);

        await PublishAssignmentAsync(c, c.Essay);
        await PublishAssignmentAsync(c, c.Exam);

        (await StatusOfAsync(c.StrongEnrolment)).ShouldBe(EnrolmentStatus.Completed);
        (await StatusOfAsync(c.WeakEnrolment)).ShouldBe(EnrolmentStatus.Completed);
        (await StatusOfAsync(lateEnrolments[0])).ShouldBe(EnrolmentStatus.Completed); // 0 >= 0: total 0 from missing work, quiz ignored
        (await GradesAsync()).ShouldNotContain(g => g.SubmissionId == quizSubmission);
    }

    [DbFact]
    public async Task A_withdrawn_student_is_never_completed()
    {
        var c = await NewCohortAsync();
        using var withdraw = await PatchStatusAsync(c.StrongEnrolment, "withdrawn");
        withdraw.StatusCode.ShouldBe(HttpStatusCode.OK);
        await SetEndDateAsync(Today.AddDays(-1));

        await PublishAssignmentAsync(c, c.Essay);
        await PublishAssignmentAsync(c, c.Exam);

        (await StatusOfAsync(c.StrongEnrolment)).ShouldBe(EnrolmentStatus.Withdrawn);
    }

    [DbFact]
    public async Task The_course_director_still_cannot_see_materials_or_publish()
    {
        var c = await NewCohortAsync();
        var material = await UploadPdfOkAsync(c.Ta, OfferingId);

        using var list = await Director.GetAsync($"/api/offerings/{OfferingId}/materials");
        using var download = await Director.GetAsync($"/api/offerings/{OfferingId}/materials/{material}/download");
        using var publish = await PublishAllAsync(Director, OfferingId, c.Essay);

        list.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        download.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        publish.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public void The_daily_job_waits_until_the_next_02_00_utc()
    {
        CompletionBackgroundService.DelayUntilNextRun(new DateTimeOffset(2026, 3, 1, 1, 0, 0, TimeSpan.Zero)).ShouldBe(TimeSpan.FromHours(1));
        CompletionBackgroundService.DelayUntilNextRun(new DateTimeOffset(2026, 3, 1, 2, 0, 0, TimeSpan.Zero)).ShouldBe(TimeSpan.FromHours(24)); // exactly now: tomorrow
        CompletionBackgroundService.DelayUntilNextRun(new DateTimeOffset(2026, 3, 1, 23, 30, 0, TimeSpan.Zero)).ShouldBe(TimeSpan.FromHours(2.5));
    }
}
