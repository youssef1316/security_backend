using SecureLearn.Domain.Enums;

namespace SecureLearn.Application.Features.Gradebook;

/// <summary>
/// One submission of one student with its grade, as the calculator reads it. <paramref name="Status"/> and
/// <paramref name="Mark"/> are null when the submission has no (visible) grade.
/// </summary>
public sealed record GradebookSubmissionMark(Guid AssignmentId, Guid StudentId, int AttemptNo, GradeStatus? Status, decimal? Mark);
