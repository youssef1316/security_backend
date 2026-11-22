namespace SecureLearn.Application.Features.Grades;

/// <summary>The outcome of a bulk publish: how many drafts were released (all of them, or none: one transaction).</summary>
public sealed record BulkPublishResultDto(Guid AssignmentId, int PublishedCount, IReadOnlyList<Guid> SubmissionIds);
