using SecureLearn.Application.Features.Assignments;

namespace SecureLearn.Application.Tests.Features.Assignments;

public sealed class AssignmentValidatorTests
{
    private static readonly DateTimeOffset Due = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly CreateAssignmentRequestValidator Create = new();
    private static readonly UpdateAssignmentRequestValidator Update = new();

    private static CreateAssignmentRequest Req(int? week = null, bool graded = false, decimal? weight = null) =>
        new("Essay", null, Due, 100m, week, graded, weight);

    [Fact]
    public void An_ungraded_assignment_without_weight_or_week_is_valid()
    {
        Create.Validate(Req()).IsValid.ShouldBeTrue();
        Create.Validate(Req(week: 1)).IsValid.ShouldBeTrue();
        Create.Validate(Req(week: 12)).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    [InlineData(-3)]
    public void The_week_must_be_1_to_12(int week) => Create.Validate(Req(week: week)).IsValid.ShouldBeFalse();

    [Theory]
    [InlineData(0.01)]
    [InlineData(50)]
    [InlineData(100)]
    public void A_graded_assignment_needs_a_weight_above_0_up_to_100(double weight) =>
        Create.Validate(Req(graded: true, weight: (decimal)weight)).IsValid.ShouldBeTrue();

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    [InlineData(-5.0)]
    [InlineData(100.01)]
    [InlineData(10.555)]
    public void A_graded_assignment_with_a_missing_or_out_of_range_weight_is_invalid(double? weight) =>
        Create.Validate(Req(graded: true, weight: weight is null ? null : (decimal)weight)).IsValid.ShouldBeFalse();

    [Fact]
    public void An_ungraded_assignment_must_not_send_a_weight()
    {
        Create.Validate(Req(graded: false, weight: 20m)).IsValid.ShouldBeFalse();
        Update.Validate(new UpdateAssignmentRequest("Essay", null, Due, 100m, null, false, 20m)).IsValid.ShouldBeFalse();
        Update.Validate(new UpdateAssignmentRequest("Essay", null, Due, 100m, null, true, 20m)).IsValid.ShouldBeTrue();
    }
}
