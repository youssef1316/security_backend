namespace SecureLearn.Application.Features.Gradebook;

/// <summary>The calculator's answer for one student.</summary>
public sealed record GradebookOutcome(
    IReadOnlyList<GradebookCellDto> Cells,
    decimal? OverallPercent,
    bool IsProvisional,
    GradebookResult? Result);
