using SecureLearn.Application.Features.Grades;

namespace SecureLearn.Application.Features.Submissions;

/// <summary>A submission as TA, Lecturer and Course Director see it, with its grade (draft or published) when it has one. Never holds the storage key.</summary>
public sealed record StaffSubmissionDto(
    Guid Id,
    Guid AssignmentId,
    Guid StudentId,
    string StudentName,
    string? StudentUniversityId,
    int AttemptNo,
    string OriginalFilename,
    string ContentType,
    long SizeBytes,
    string Sha256,
    DateTimeOffset SubmittedAt,
    bool IsLate,
    GradeDto? Grade);
