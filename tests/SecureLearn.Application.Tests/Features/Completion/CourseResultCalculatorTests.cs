using SecureLearn.Application.Features.Completion;

namespace SecureLearn.Application.Tests.Features.Completion;

public sealed class CourseResultCalculatorTests
{
    [Fact]
    public void The_total_is_the_sum_of_mark_over_max_times_weight()
    {
        var total = CourseResultCalculator.Total(
        [
            new GradedAssignmentScore(MaxMark: 100m, WeightPercent: 40m, PublishedMark: 80m), // 32
            new GradedAssignmentScore(MaxMark: 50m, WeightPercent: 60m, PublishedMark: 25m),  // 30
        ]);

        total.ShouldBe(62m);
    }

    [Fact]
    public void No_submission_or_nothing_published_counts_as_zero()
    {
        var total = CourseResultCalculator.Total(
        [
            new GradedAssignmentScore(100m, 50m, 100m), // 50
            new GradedAssignmentScore(100m, 50m, null), // 0
        ]);

        total.ShouldBe(50m);
    }

    [Fact]
    public void Full_marks_everywhere_with_weights_of_100_give_100_and_an_empty_list_gives_0()
    {
        CourseResultCalculator.Total([new GradedAssignmentScore(20m, 30m, 20m), new GradedAssignmentScore(80m, 70m, 80m)]).ShouldBe(100m);
        CourseResultCalculator.Total([]).ShouldBe(0m);
    }

    [Fact]
    public void The_total_is_rounded_to_two_decimals_like_what_a_student_sees()
    {
        // 1/3 of 100% weight = 33.3333...
        CourseResultCalculator.Total([new GradedAssignmentScore(3m, 100m, 1m)]).ShouldBe(33.33m);
        CourseResultCalculator.Total([new GradedAssignmentScore(3m, 100m, 2m)]).ShouldBe(66.67m);
    }

    [Fact]
    public void A_zero_max_mark_never_divides_by_zero()
    {
        CourseResultCalculator.Total([new GradedAssignmentScore(0m, 100m, 5m)]).ShouldBe(0m);
    }
}
