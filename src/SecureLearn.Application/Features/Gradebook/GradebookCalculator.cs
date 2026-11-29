using SecureLearn.Domain.Enums;

namespace SecureLearn.Application.Features.Gradebook;

/// <summary>
/// The gradebook rules of ONE student. Pure arithmetic (no database, no clock: "now" is passed in), so every rule is unit-tested.
/// <list type="bullet">
/// <item>The mark of a cell is the grade of the student's LATEST submission (highest attempt number).</item>
/// <item>No submission: after the due date the cell is <c>Missing</c> (counts as 0); before it, <c>NotDue</c> (left out).</item>
/// <item>Submitted without a grade, or with a draft the caller may not see: <c>AwaitingGrade</c> (left out, it is not 0).</item>
/// <item>A draft is only shown when <c>includeDrafts</c> is true (TA / Lecturer of the offering; decided by the server, never by the client).</item>
/// <item>Ungraded assignments get a cell but never count. Counted = graded, with a weight, with a visible mark OR Missing.</item>
/// <item>Overall = sum(mark / max mark x weight) / sum(weight of the counted assignments) x 100, rounded to 2 decimals; null when nothing counts.</item>
/// <item>Pass when the overall grade is at least the passing grade. Provisional when a Draft mark is part of the overall grade.</item>
/// </list>
/// </summary>
public static class GradebookCalculator
{
    public static GradebookOutcome Calculate(
        IReadOnlyList<GradebookAssignmentDto> assignments,
        IEnumerable<GradebookSubmissionMark> studentSubmissions,
        decimal passingGrade,
        bool includeDrafts,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(assignments);
        ArgumentNullException.ThrowIfNull(studentSubmissions);

        // The latest attempt per assignment (the gateway already sends only those, but the rule lives here too).
        var latest = studentSubmissions
            .GroupBy(s => s.AssignmentId)
            .ToDictionary(g => g.Key, g => g.MaxBy(s => s.AttemptNo)!);

        var cells = new List<GradebookCellDto>(assignments.Count);
        var weightedSum = 0m;
        var weightSum = 0m;
        var provisional = false;

        foreach (var assignment in assignments)
        {
            var cell = latest.TryGetValue(assignment.Id, out var submission)
                ? CellOf(assignment.Id, submission, includeDrafts)
                : new GradebookCellDto(assignment.Id, now > assignment.DueAt ? GradebookCellState.Missing : GradebookCellState.NotDue, null);
            cells.Add(cell);

            if (!assignment.IsGraded || assignment.WeightPercent is not { } weight || weight <= 0 || assignment.MaxMark <= 0)
            {
                continue; // ungraded (or malformed): shown, never counted
            }

            switch (cell.State)
            {
                case GradebookCellState.Published or GradebookCellState.Draft:
                    weightedSum += cell.Mark!.Value / assignment.MaxMark * weight;
                    weightSum += weight;
                    provisional |= cell.State == GradebookCellState.Draft;
                    break;
                case GradebookCellState.Missing:
                    weightSum += weight; // never submitted and overdue counts as 0
                    break;
            }
        }

        if (weightSum <= 0)
        {
            return new GradebookOutcome(cells, null, false, null);
        }

        var overall = decimal.Round(weightedSum / weightSum * 100m, 2, MidpointRounding.AwayFromZero);
        return new GradebookOutcome(cells, overall, provisional, overall >= passingGrade ? GradebookResult.Pass : GradebookResult.Fail);
    }

    private static GradebookCellDto CellOf(Guid assignmentId, GradebookSubmissionMark submission, bool includeDrafts) =>
        (submission.Status, submission.Mark) switch
        {
            (GradeStatus.Published, { } mark) => new GradebookCellDto(assignmentId, GradebookCellState.Published, mark),
            (GradeStatus.Draft, { } mark) when includeDrafts => new GradebookCellDto(assignmentId, GradebookCellState.Draft, mark),
            _ => new GradebookCellDto(assignmentId, GradebookCellState.AwaitingGrade, null),
        };
}
