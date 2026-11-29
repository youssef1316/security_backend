namespace SecureLearn.Application.Features.Completion;

/// <summary>The PUBLISHED mark of a student's latest submission of a graded assignment.</summary>
public sealed record LatestPublishedMark(Guid StudentId, Guid AssignmentId, decimal Mark);
