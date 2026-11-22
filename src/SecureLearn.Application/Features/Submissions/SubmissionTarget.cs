namespace SecureLearn.Application.Features.Submissions;

/// <summary>An assignment that IS part of the route's offering: what a submit or a staff list needs from it.</summary>
public sealed record SubmissionTarget(Guid AssignmentId, string Title, DateTimeOffset DueAt);
