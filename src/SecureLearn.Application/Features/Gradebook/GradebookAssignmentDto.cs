namespace SecureLearn.Application.Features.Gradebook;

/// <summary>One column of the gradebook. <paramref name="WeightPercent"/> is null when the assignment is not graded.</summary>
public sealed record GradebookAssignmentDto(
    Guid Id,
    string Title,
    decimal MaxMark,
    bool IsGraded,
    decimal? WeightPercent,
    DateTimeOffset DueAt);
