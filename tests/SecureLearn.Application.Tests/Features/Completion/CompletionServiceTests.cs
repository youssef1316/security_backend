using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Features.Completion;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;

namespace SecureLearn.Application.Tests.Features.Completion;

/// <summary>The completion rules with fake ports: end date, weights = 100, everything published, total vs passing grade, system audit.</summary>
public sealed class CompletionServiceTests
{
    private static readonly DateOnly EndDate = new(2026, 12, 15);

    private readonly ICompletionGateway _gateway = Substitute.For<ICompletionGateway>();
    private readonly IAuditLogger _audit = Substitute.For<IAuditLogger>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IClock _clock = Substitute.For<IClock>();
    private readonly Guid _offering = Guid.NewGuid();
    private readonly Guid _essay = Guid.NewGuid();
    private readonly Guid _exam = Guid.NewGuid();
    private readonly CompletionService _service;

    public CompletionServiceTests()
    {
        SetToday(EndDate.AddDays(1)); // the semester is over
        _gateway.FindOfferingAsync(_offering, Arg.Any<CancellationToken>()).Returns(new CompletionOffering(_offering, EndDate, 50m));
        _gateway.ListGradedAssignmentsAsync(_offering, Arg.Any<CancellationToken>())
            .Returns([new CompletionAssignment(_essay, 100m, 40m), new CompletionAssignment(_exam, 100m, 60m)]);
        _gateway.AllGradedAssignmentsPublishedAsync(_offering, Arg.Any<CancellationToken>()).Returns(true);
        _service = new CompletionService(_gateway, _audit, _unitOfWork, _clock);
    }

    private void SetToday(DateOnly day) => _clock.UtcNow.Returns(new DateTimeOffset(day.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero));

    private Enrolment ActiveStudent(decimal essayMark, decimal? examMark)
    {
        var student = Guid.NewGuid();
        var enrolment = Enrolment.Enrol(student, _offering, Guid.NewGuid(), DateTimeOffset.UnixEpoch);
        var marks = new List<LatestPublishedMark> { new(student, _essay, essayMark) };
        if (examMark is { } exam)
        {
            marks.Add(new LatestPublishedMark(student, _exam, exam));
        }

        Enrolments.Add(enrolment);
        Marks.AddRange(marks);
        _gateway.ListActiveEnrolmentsForUpdateAsync(_offering, Arg.Any<CancellationToken>()).Returns(Enrolments);
        _gateway.ListLatestPublishedMarksAsync(_offering, Arg.Any<CancellationToken>()).Returns(Marks);
        return enrolment;
    }

    private List<Enrolment> Enrolments { get; } = [];

    private List<LatestPublishedMark> Marks { get; } = [];

    [Fact]
    public async Task A_student_at_or_above_the_passing_grade_is_completed_with_a_system_audit_row_in_one_save()
    {
        var passes = ActiveStudent(essayMark: 100m, examMark: 25m);   // 40 + 15 = 55
        var exactly = ActiveStudent(essayMark: 50m, examMark: 50m);   // 20 + 30 = 50 (the passing grade itself passes)

        var completed = await _service.EvaluateOfferingAsync(_offering, CancellationToken.None);

        completed.ShouldBe(2);
        passes.Status.ShouldBe(EnrolmentStatus.Completed);
        exactly.Status.ShouldBe(EnrolmentStatus.Completed);
        _audit.Received(2).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.EnrolmentAutoComplete && e.BySystem && e.UserId == null));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_student_below_the_passing_grade_stays_active_and_a_missing_submission_counts_as_zero()
    {
        var below = ActiveStudent(essayMark: 100m, examMark: 9m);     // 40 + 5.4 = 45.4
        var noExam = ActiveStudent(essayMark: 100m, examMark: null);  // 40 + 0

        var completed = await _service.EvaluateOfferingAsync(_offering, CancellationToken.None);

        completed.ShouldBe(0);
        below.Status.ShouldBe(EnrolmentStatus.Active);
        noExam.Status.ShouldBe(EnrolmentStatus.Active);
        _audit.DidNotReceiveWithAnyArgs().Add(default!);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Fact]
    public async Task Only_the_students_who_passed_complete_in_a_mixed_group()
    {
        var passes = ActiveStudent(80m, 80m);
        var fails = ActiveStudent(10m, 10m);

        var completed = await _service.EvaluateOfferingAsync(_offering, CancellationToken.None);

        completed.ShouldBe(1);
        passes.Status.ShouldBe(EnrolmentStatus.Completed);
        fails.Status.ShouldBe(EnrolmentStatus.Active);
    }

    [Theory]
    [InlineData(0)]   // on the end date itself the semester is still running
    [InlineData(-30)] // well before
    public async Task Nobody_completes_until_the_day_after_the_end_date(int daysAfterEnd)
    {
        SetToday(EndDate.AddDays(daysAfterEnd));
        var student = ActiveStudent(100m, 100m);

        var completed = await _service.EvaluateOfferingAsync(_offering, CancellationToken.None);

        completed.ShouldBe(0);
        student.Status.ShouldBe(EnrolmentStatus.Active);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Fact]
    public async Task The_day_after_the_end_date_is_enough()
    {
        SetToday(EndDate.AddDays(1));
        var student = ActiveStudent(100m, 100m);

        (await _service.EvaluateOfferingAsync(_offering, CancellationToken.None)).ShouldBe(1);
        student.Status.ShouldBe(EnrolmentStatus.Completed);
    }

    [Theory]
    [InlineData(99.99)]
    [InlineData(100.01)]
    [InlineData(0)]
    public async Task Nobody_completes_unless_the_weights_total_exactly_100(double secondWeight)
    {
        _gateway.ListGradedAssignmentsAsync(_offering, Arg.Any<CancellationToken>())
            .Returns([new CompletionAssignment(_essay, 100m, 0m + (decimal)secondWeight)]);
        var student = ActiveStudent(100m, 100m);

        (await _service.EvaluateOfferingAsync(_offering, CancellationToken.None)).ShouldBe(0);
        student.Status.ShouldBe(EnrolmentStatus.Active);
    }

    [Fact]
    public async Task Nobody_completes_while_a_graded_assignment_is_not_fully_published()
    {
        _gateway.AllGradedAssignmentsPublishedAsync(_offering, Arg.Any<CancellationToken>()).Returns(false);
        var student = ActiveStudent(100m, 100m);

        (await _service.EvaluateOfferingAsync(_offering, CancellationToken.None)).ShouldBe(0);
        student.Status.ShouldBe(EnrolmentStatus.Active);
        await _gateway.DidNotReceiveWithAnyArgs().ListActiveEnrolmentsForUpdateAsync(default, default);
    }

    [Fact]
    public async Task An_offering_with_no_graded_assignment_or_that_does_not_exist_completes_nobody()
    {
        _gateway.ListGradedAssignmentsAsync(_offering, Arg.Any<CancellationToken>()).Returns([]);
        ActiveStudent(100m, 100m);
        (await _service.EvaluateOfferingAsync(_offering, CancellationToken.None)).ShouldBe(0);

        (await _service.EvaluateOfferingAsync(Guid.NewGuid(), CancellationToken.None)).ShouldBe(0);
    }

    [Fact]
    public async Task The_daily_job_candidates_are_the_offerings_that_ended_before_today()
    {
        SetToday(new DateOnly(2027, 1, 10));
        var ids = new[] { _offering };
        _gateway.ListEndedOfferingIdsWithActiveEnrolmentsAsync(new DateOnly(2027, 1, 10), Arg.Any<CancellationToken>()).Returns(ids);

        (await _service.ListOfferingsToEvaluateAsync(CancellationToken.None)).ShouldBe(ids);
    }
}
