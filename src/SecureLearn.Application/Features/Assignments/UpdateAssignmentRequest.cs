namespace SecureLearn.Application.Features.Assignments;

/// <summary>Body of <c>PUT /api/offerings/{offeringId}/assignments/{assignmentId}</c>: the full new state (PUT replaces).</summary>
public sealed record UpdateAssignmentRequest(string? Title, string? Instructions, DateTimeOffset? DueAt, decimal? MaxMark);
