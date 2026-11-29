using SecureLearn.Application.Features.Gradebook;
using SecureLearn.Domain.Enums;

namespace SecureLearn.Application.Tests.Features.Gradebook;

/// <summary>The gradebook rules (R1-R6, D1-D3 of GRADEBOOK_PLAN.md) on plain objects: no database, no clock.</summary>
public sealed class GradebookCalculatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Past = Now.AddDays(-1);
    private static readonly DateTimeOffset Future = Now.AddDays(1);

    private static GradebookAssignmentDto Graded(decimal weight, DateTimeOffset? due = null, decimal max = 100m) =>
        new(Guid.NewGuid(), "A", max, true, weight, due ?? Past);

    private static GradebookAssignmentDto Ungraded(DateTimeOffset? due = null) =>
        new(Guid.NewGuid(), "U", 100m, false, null, due ?? Past);

    private static GradebookSubmissionMark Sub(GradebookAssignmentDto a, decimal? mark, GradeStatus? status, int attempt = 1) =>
        new(a.Id, Guid.NewGuid(), attempt, status, mark);

    private static GradebookSubmissionMark Pub(GradebookAssignmentDto a, decimal mark, int attempt = 1) => Sub(a, mark, GradeStatus.Published, attempt);

    private static GradebookSubmissionMark Draft(GradebookAssignmentDto a, decimal mark, int attempt = 1) => Sub(a, mark, GradeStatus.Draft, attempt);

    private static GradebookOutcome Run(
        GradebookAssignmentDto[] assignments, GradebookSubmissionMark[] subs, bool drafts = true, decimal passing = 50m) =>
        GradebookCalculator.Calculate(assignments, subs, passing, drafts, Now);

    // ---------- the overall grade ----------

    [Fact]
    public void Overall_is_the_percent_of_the_weight_set_so_far()
    {
        var a = Graded(30m);
        var b = Graded(20m, max: 50m);

        var outcome = Run([a, b], [Pub(a, 60m), Pub(b, 25m)]); // 0.6*30 + 0.5*20 = 28 of 50 weight = 56%

        outcome.OverallPercent.ShouldBe(56m);
        outcome.Result.ShouldBe(GradebookResult.Pass);
        outcome.IsProvisional.ShouldBeFalse();
    }

    [Fact]
    public void Overall_is_rounded_to_two_decimals_away_from_zero()
    {
        var a = Graded(30m);
        var b = Graded(30m);
        var c = Graded(40m);

        var outcome = Run([a, b, c], [Pub(a, 100m), Pub(b, 100m), Pub(c, 66.67m)]); // 30 + 30 + 26.668 = 86.668 -> 86.67

        outcome.OverallPercent.ShouldBe(86.67m);
    }

    [Fact]
    public void A_half_cent_rounds_up()
    {
        var a = Graded(100m, max: 1000m);

        Run([a], [Pub(a, 500.05m)]).OverallPercent.ShouldBe(50.01m); // 50.005 -> 50.01
    }

    // ---------- missing / not due (D1) ----------

    [Fact]
    public void No_submission_after_the_due_date_is_missing_and_counts_as_zero()
    {
        var a = Graded(50m);
        var b = Graded(50m);

        var outcome = Run([a, b], [Pub(a, 100m)]);

        outcome.Cells[1].State.ShouldBe(GradebookCellState.Missing);
        outcome.Cells[1].Mark.ShouldBeNull();
        outcome.OverallPercent.ShouldBe(50m);
    }

    [Fact]
    public void No_submission_before_the_due_date_is_not_due_and_left_out()
    {
        var a = Graded(50m);
        var b = Graded(50m, Future);

        var outcome = Run([a, b], [Pub(a, 80m)]);

        outcome.Cells[1].State.ShouldBe(GradebookCellState.NotDue);
        outcome.OverallPercent.ShouldBe(80m);
    }

    [Fact]
    public void The_due_date_itself_is_not_yet_overdue()
    {
        var a = Graded(50m, Now);

        Run([a], []).Cells[0].State.ShouldBe(GradebookCellState.NotDue);
    }

    [Fact]
    public void All_missing_gives_zero_and_fail()
    {
        var outcome = Run([Graded(40m), Graded(60m)], []);

        outcome.OverallPercent.ShouldBe(0m);
        outcome.Result.ShouldBe(GradebookResult.Fail);
        outcome.Cells.ShouldAllBe(c => c.State == GradebookCellState.Missing);
    }

    // ---------- nothing counts (R6) ----------

    [Fact]
    public void No_assignments_gives_no_overall_and_no_result()
    {
        var outcome = Run([], []);

        outcome.Cells.ShouldBeEmpty();
        outcome.OverallPercent.ShouldBeNull();
        outcome.Result.ShouldBeNull();
        outcome.IsProvisional.ShouldBeFalse();
    }

    [Fact]
    public void Only_not_due_or_awaiting_assignments_give_no_overall()
    {
        var a = Graded(50m, Future);
        var b = Graded(50m);

        var outcome = Run([a, b], [Sub(b, null, null)]);

        outcome.OverallPercent.ShouldBeNull();
        outcome.Result.ShouldBeNull();
    }

    [Fact]
    public void Zero_counted_weight_gives_no_overall_and_never_divides_by_zero()
    {
        var zero = new GradebookAssignmentDto(Guid.NewGuid(), "Z", 100m, true, 0m, Past);

        var outcome = Run([zero], [Pub(zero, 100m)]);

        outcome.OverallPercent.ShouldBeNull();
        outcome.Result.ShouldBeNull();
    }

    [Fact]
    public void A_graded_assignment_without_a_weight_is_never_counted()
    {
        var noWeight = new GradebookAssignmentDto(Guid.NewGuid(), "N", 100m, true, null, Past);

        Run([noWeight], []).OverallPercent.ShouldBeNull();
    }

    // ---------- ungraded assignments (R1) ----------

    [Fact]
    public void An_ungraded_assignment_gets_a_cell_but_never_counts()
    {
        var graded = Graded(100m);
        var ungraded = Ungraded();

        var outcome = Run([graded, ungraded], [Pub(graded, 70m)]); // the ungraded one is Missing but must not pull the grade down

        outcome.Cells.Count.ShouldBe(2);
        outcome.Cells[1].State.ShouldBe(GradebookCellState.Missing);
        outcome.OverallPercent.ShouldBe(70m);
    }

    [Fact]
    public void A_mark_on_an_ungraded_assignment_is_shown_but_not_counted()
    {
        var graded = Graded(100m);
        var ungraded = Ungraded();

        var outcome = Run([graded, ungraded], [Pub(graded, 40m), Pub(ungraded, 100m)]);

        outcome.Cells[1].Mark.ShouldBe(100m);
        outcome.OverallPercent.ShouldBe(40m);
    }

    // ---------- submitted but not marked (D2) ----------

    [Fact]
    public void Submitted_without_a_grade_is_awaiting_and_left_out_not_zero()
    {
        var a = Graded(50m);
        var b = Graded(50m);

        var outcome = Run([a, b], [Pub(a, 90m), Sub(b, null, null)]);

        outcome.Cells[1].State.ShouldBe(GradebookCellState.AwaitingGrade);
        outcome.Cells[1].Mark.ShouldBeNull();
        outcome.OverallPercent.ShouldBe(90m);
    }

    // ---------- latest attempt (R2) ----------

    [Fact]
    public void The_latest_attempt_is_used_whatever_the_order_of_the_input()
    {
        var a = Graded(100m);

        var outcome = Run([a], [Pub(a, 90m, attempt: 1), Pub(a, 30m, attempt: 3), Pub(a, 60m, attempt: 2)]);

        outcome.Cells[0].Mark.ShouldBe(30m);
        outcome.OverallPercent.ShouldBe(30m);
    }

    [Fact]
    public void A_newer_ungraded_attempt_hides_the_older_mark()
    {
        var a = Graded(100m);

        var outcome = Run([a], [Pub(a, 90m, attempt: 1), Sub(a, null, null, attempt: 2)]);

        outcome.Cells[0].State.ShouldBe(GradebookCellState.AwaitingGrade);
        outcome.OverallPercent.ShouldBeNull();
    }

    // ---------- draft vs published per role (D3) ----------

    [Fact]
    public void Staff_see_a_draft_and_the_overall_grade_is_provisional()
    {
        var a = Graded(50m);
        var b = Graded(50m);

        var outcome = Run([a, b], [Pub(a, 100m), Draft(b, 50m)], drafts: true);

        outcome.Cells[1].State.ShouldBe(GradebookCellState.Draft);
        outcome.Cells[1].Mark.ShouldBe(50m);
        outcome.OverallPercent.ShouldBe(75m);
        outcome.IsProvisional.ShouldBeTrue();
    }

    [Fact]
    public void The_director_sees_a_draft_as_awaiting_and_it_is_left_out()
    {
        var a = Graded(50m);
        var b = Graded(50m);

        var outcome = Run([a, b], [Pub(a, 100m), Draft(b, 50m)], drafts: false);

        outcome.Cells[1].State.ShouldBe(GradebookCellState.AwaitingGrade);
        outcome.Cells[1].Mark.ShouldBeNull();
        outcome.OverallPercent.ShouldBe(100m);
        outcome.IsProvisional.ShouldBeFalse();
    }

    [Fact]
    public void Only_published_marks_means_not_provisional_even_for_staff()
    {
        var a = Graded(100m);

        Run([a], [Pub(a, 10m)], drafts: true).IsProvisional.ShouldBeFalse();
    }

    [Fact]
    public void A_draft_on_an_ungraded_assignment_does_not_make_the_overall_provisional()
    {
        var graded = Graded(100m);
        var ungraded = Ungraded();

        var outcome = Run([graded, ungraded], [Pub(graded, 80m), Draft(ungraded, 5m)]);

        outcome.IsProvisional.ShouldBeFalse();
    }

    // ---------- pass / fail (R5) ----------

    [Theory]
    [InlineData(50, 50, GradebookResult.Pass)]
    [InlineData(49.99, 50, GradebookResult.Fail)]
    [InlineData(0, 0, GradebookResult.Pass)]
    [InlineData(60, 75, GradebookResult.Fail)]
    public void Pass_when_the_overall_is_at_least_the_passing_grade(double mark, double passing, GradebookResult expected)
    {
        var a = Graded(100m);

        Run([a], [Pub(a, (decimal)mark)], passing: (decimal)passing).Result.ShouldBe(expected);
    }

    [Fact]
    public void Cells_are_one_per_assignment_in_the_same_order()
    {
        var a = Graded(10m);
        var b = Ungraded();
        var c = Graded(10m, Future);

        var outcome = Run([a, b, c], []);

        outcome.Cells.Select(x => x.AssignmentId).ShouldBe([a.Id, b.Id, c.Id]);
    }
}
