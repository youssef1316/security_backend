namespace SecureLearn.Application.Features.Completion;

/// <summary>
/// One graded assignment as seen by one student: its mark ceiling, its weight (percent of the course total) and the student's
/// PUBLISHED mark of the latest submission (null = no submission, or nothing published: it counts as 0).
/// </summary>
public sealed record GradedAssignmentScore(decimal MaxMark, decimal WeightPercent, decimal? PublishedMark);
