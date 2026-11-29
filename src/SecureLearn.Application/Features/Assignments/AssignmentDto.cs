namespace SecureLearn.Application.Features.Assignments;

/// <summary>
/// An assignment as staff and students see it. <c>WeekNumber</c> = weekly segment 1..12 (null = "General"). <c>IsGraded</c> =
/// counts towards the course total with <c>WeightPercent</c> (null when ungraded).
/// </summary>
public sealed record AssignmentDto(
    Guid Id,
    Guid OfferingId,
    string Title,
    string? Instructions,
    DateTimeOffset DueAt,
    decimal MaxMark,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    int? WeekNumber,
    bool IsGraded,
    decimal? WeightPercent);
