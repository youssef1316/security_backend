namespace SecureLearn.Application.Features.Gradebook;

/// <summary>
/// One row of the gradebook. <paramref name="Cells"/> has exactly one entry per assignment, in the same order. The overall grade,
/// the provisional flag and Pass / Fail are worked out on the server; <paramref name="OverallPercent"/> and
/// <paramref name="Result"/> are null while nothing counts yet.
/// </summary>
public sealed record GradebookStudentDto(
    Guid StudentId,
    string DisplayName,
    IReadOnlyList<GradebookCellDto> Cells,
    decimal? OverallPercent,
    bool IsProvisional,
    GradebookResult? Result);
