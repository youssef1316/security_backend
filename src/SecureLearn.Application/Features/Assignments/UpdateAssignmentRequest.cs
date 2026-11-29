namespace SecureLearn.Application.Features.Assignments;

/// <summary>
/// Body of <c>PUT /api/offerings/{offeringId}/assignments/{assignmentId}</c>: the full new state (PUT replaces).
/// Once any grade of the assignment is published, <c>IsGraded</c> and <c>WeightPercent</c> can no longer change (409).
/// </summary>
public sealed record UpdateAssignmentRequest(
    string? Title,
    string? Instructions,
    DateTimeOffset? DueAt,
    decimal? MaxMark,
    int? WeekNumber = null,
    bool? IsGraded = null,
    decimal? WeightPercent = null);
