using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Tests.Entities;

public sealed class AssignmentAndSubmissionTests
{
    private static readonly DateTimeOffset Due = TestData.Now.AddDays(7);

    private static Assignment NewAssignment(decimal maxMark = 100m) =>
        Assignment.Create(TestData.Id(), "Essay", null, Due, maxMark, TestData.Id());

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1000)]
    public void Max_mark_must_be_above_zero_and_fit_the_column(double maxMark)
    {
        var ex = Should.Throw<DomainException>(() => NewAssignment((decimal)maxMark));

        ex.Code.ShouldBe("assignment.max_mark_invalid");
    }

    [Fact]
    public void Max_mark_accepts_the_column_limit()
    {
        NewAssignment(Assignment.MaxMarkLimit).MaxMark.ShouldBe(999.99m);
    }

    [Fact]
    public void Due_date_is_required()
    {
        var ex = Should.Throw<DomainException>(() =>
            Assignment.Create(TestData.Id(), "Essay", null, default, 10m, TestData.Id()));

        ex.Code.ShouldBe("assignment.due_at_invalid");
    }

    [Fact]
    public void Deadline_is_inclusive_only_after_it_has_passed_it_is_late()
    {
        var assignment = NewAssignment();

        assignment.IsLate(Due.AddSeconds(-1)).ShouldBeFalse();
        assignment.IsLate(Due).ShouldBeFalse();
        assignment.IsLate(Due.AddSeconds(1)).ShouldBeTrue();
    }

    // ---- weeks, graded / ungraded and weight ----
    [Fact]
    public void A_new_assignment_is_ungraded_with_no_weight_and_no_week_by_default()
    {
        var assignment = NewAssignment();

        assignment.IsGraded.ShouldBeFalse();
        assignment.WeightPercent.ShouldBeNull();
        assignment.WeekNumber.ShouldBeNull();
    }

    [Fact]
    public void A_graded_assignment_keeps_its_weight_and_week()
    {
        var assignment = Assignment.Create(TestData.Id(), "Essay", null, Due, 100m, TestData.Id(), weekNumber: 3, isGraded: true, weightPercent: 25.5m);

        assignment.IsGraded.ShouldBeTrue();
        assignment.WeightPercent.ShouldBe(25.5m);
        assignment.WeekNumber.ShouldBe(3);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100.01)]
    [InlineData(10.123)]
    public void A_graded_assignment_needs_a_weight_above_0_and_at_most_100(double weight)
    {
        var ex = Should.Throw<DomainException>(() =>
            Assignment.Create(TestData.Id(), "Essay", null, Due, 100m, TestData.Id(), isGraded: true, weightPercent: (decimal)weight));

        ex.Code.ShouldBe("assignment.weight_invalid");
    }

    [Fact]
    public void A_graded_assignment_without_a_weight_is_rejected()
    {
        Should.Throw<DomainException>(() => Assignment.Create(TestData.Id(), "Essay", null, Due, 100m, TestData.Id(), isGraded: true))
            .Code.ShouldBe("assignment.weight_invalid");
    }

    [Fact]
    public void An_ungraded_assignment_may_not_carry_a_weight()
    {
        Should.Throw<DomainException>(() =>
                Assignment.Create(TestData.Id(), "Essay", null, Due, 100m, TestData.Id(), isGraded: false, weightPercent: 10m))
            .Code.ShouldBe("assignment.weight_invalid");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void Week_must_be_1_to_12(int week)
    {
        Should.Throw<DomainException>(() => Assignment.Create(TestData.Id(), "Essay", null, Due, 100m, TestData.Id(), weekNumber: week))
            .Code.ShouldBe("assignment.week_invalid");
    }

    [Fact]
    public void Update_can_switch_grading_on_and_off()
    {
        var assignment = NewAssignment();

        assignment.Update("Essay", null, Due, 100m, weekNumber: 12, isGraded: true, weightPercent: 40m);
        assignment.IsGraded.ShouldBeTrue();
        assignment.WeightPercent.ShouldBe(40m);

        assignment.Update("Essay", null, Due, 100m);
        assignment.IsGraded.ShouldBeFalse();
        assignment.WeightPercent.ShouldBeNull();
        assignment.WeekNumber.ShouldBeNull();
    }

    private static Submission Submit(DateTimeOffset at, int attempt = 1, long size = 1024) =>
        Submission.Create(TestData.Id(), TestData.Id(), attempt, "off/key", "essay.pdf", "application/pdf", size,
            TestData.Sha, at, Due);

    [Fact]
    public void Submission_on_time_is_not_late()
    {
        Submit(Due.AddMinutes(-1)).IsLate.ShouldBeFalse();
        Submit(Due).IsLate.ShouldBeFalse();
    }

    [Fact]
    public void Submission_after_the_due_date_is_flagged_late_by_the_domain()
    {
        Submit(Due.AddMinutes(1)).IsLate.ShouldBeTrue();
    }

    [Fact]
    public void Submission_requires_attempt_one_or_more_and_a_non_empty_file()
    {
        Should.Throw<DomainException>(() => Submit(Due, attempt: 0)).Code.ShouldBe("submission.attempt_invalid");
        Should.Throw<DomainException>(() => Submit(Due, size: 0)).Code.ShouldBe("submission.size_invalid");
    }

    [Fact]
    public void Submission_rejects_a_malformed_sha256()
    {
        var ex = Should.Throw<DomainException>(() =>
            Submission.Create(TestData.Id(), TestData.Id(), 1, "k", "f.pdf", "application/pdf", 1, "not-a-hash", Due, Due));

        ex.Code.ShouldBe("submission.sha256_invalid");
    }

    [Fact]
    public void Sha256_is_normalised_to_lower_case()
    {
        var submission = Submission.Create(TestData.Id(), TestData.Id(), 1, "k", "f.pdf", "application/pdf", 1,
            new string('A', 64), Due, Due);

        submission.Sha256.ShouldBe(new string('a', 64));
    }
}
