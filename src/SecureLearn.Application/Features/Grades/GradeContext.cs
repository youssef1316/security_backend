namespace SecureLearn.Application.Features.Grades;

/// <summary>What a grade use case needs to know about a submission that IS part of the route's offering (the IDOR check).</summary>
public sealed record GradeContext(Guid SubmissionId, Guid AssignmentId, Guid StudentId, decimal MaxMark);
