namespace SecureLearn.Application.Features.Assignments;

/// <summary>Body of <c>POST /api/offerings/{offeringId}/assignments</c>. The creator is the signed-in user (never sent).</summary>
public sealed record CreateAssignmentRequest(string? Title, string? Instructions, DateTimeOffset? DueAt, decimal? MaxMark);
