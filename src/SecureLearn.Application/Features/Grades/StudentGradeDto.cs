namespace SecureLearn.Application.Features.Grades;

/// <summary>A PUBLISHED grade as its student sees it. There is no draft, status or grader here on purpose.</summary>
public sealed record StudentGradeDto(
    Guid SubmissionId,
    Guid OfferingId,
    Guid AssignmentId,
    string AssignmentTitle,
    int AttemptNo,
    decimal Mark,
    decimal MaxMark,
    string? Feedback,
    DateTimeOffset ReleasedAt);
