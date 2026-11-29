namespace SecureLearn.Application.Features.Gradebook;

/// <summary>
/// What one gradebook cell shows (serialized as the member name). <c>Published</c> and <c>Draft</c> carry a mark. A Course Director never
/// receives <c>Draft</c>: a draft mark is shown as <c>AwaitingGrade</c> to them (D44, they only work with published grades).
/// </summary>
public enum GradebookCellState
{
    /// <summary>The latest submission has a PUBLISHED grade.</summary>
    Published,

    /// <summary>The latest submission has a DRAFT grade (TA / Lecturer only).</summary>
    Draft,

    /// <summary>Submitted, but no grade yet (or a draft the caller may not see).</summary>
    AwaitingGrade,

    /// <summary>No submission and the due date has passed: counts as 0 in the overall grade.</summary>
    Missing,

    /// <summary>No submission and the due date has not passed yet: left out of the overall grade.</summary>
    NotDue,
}
