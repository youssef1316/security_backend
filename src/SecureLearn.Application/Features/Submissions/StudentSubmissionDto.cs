namespace SecureLearn.Application.Features.Submissions;

/// <summary>
/// A student's own submission. It deliberately has NO grade, mark or status: a grade is visible only through
/// <c>/api/student/grades</c> once published, so a draft can never leak through a submission. Never holds the storage key.
/// </summary>
public sealed record StudentSubmissionDto(
    Guid Id,
    Guid OfferingId,
    Guid AssignmentId,
    string AssignmentTitle,
    int AttemptNo,
    string OriginalFilename,
    string ContentType,
    long SizeBytes,
    string Sha256,
    DateTimeOffset SubmittedAt,
    bool IsLate);
