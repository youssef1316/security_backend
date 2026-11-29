namespace SecureLearn.Application.Features.Assignments;

/// <summary>
/// Body of <c>POST /api/offerings/{offeringId}/assignments</c>. The creator is the signed-in user (never sent).
/// <c>WeekNumber</c> (1..12, none = "General"); <c>IsGraded</c> (missing or null = false) with <c>WeightPercent</c> (above 0, at most 100;
/// required when graded, not allowed otherwise).
/// </summary>
public sealed record CreateAssignmentRequest(
    string? Title,
    string? Instructions,
    DateTimeOffset? DueAt,
    decimal? MaxMark,
    int? WeekNumber = null,
    bool? IsGraded = null,
    decimal? WeightPercent = null);
