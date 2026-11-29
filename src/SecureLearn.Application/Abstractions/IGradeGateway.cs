using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Grades;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Port for grades. A submission is only found through the offering that owns it (a submission id of another offering is
/// not found: the IDOR rule). Writes only change tracked state; the service saves once together with the audit rows.
/// </summary>
public interface IGradeGateway
{
    void Add(Grade grade);

    /// <summary>The submission's grading context, or null when the submission is not in this offering.</summary>
    Task<GradeContext?> FindContextAsync(Guid offeringId, Guid submissionId, CancellationToken cancellationToken);

    /// <summary>The tracked grade of a submission, or null when it has none yet.</summary>
    Task<Grade?> FindForUpdateAsync(Guid submissionId, CancellationToken cancellationToken);

    /// <summary>
    /// How many students' LATEST submission (highest attempt number) of the assignment has no grade at all (a draft counts as a grade).
    /// Students who never submitted are not counted.
    /// </summary>
    Task<int> CountUngradedLatestSubmissionsAsync(Guid assignmentId, CancellationToken cancellationToken);

    /// <summary>The tracked DRAFT grades of every submission of the assignment (for the bulk publish).</summary>
    Task<IReadOnlyList<Grade>> ListDraftsForUpdateAsync(Guid assignmentId, CancellationToken cancellationToken);

    /// <summary>
    /// The student's own PUBLISHED grades, newest release first. Drafts are never selected. Only offerings where the student's
    /// enrolment is active or completed count (D43); a withdrawn enrolment shows nothing.
    /// </summary>
    Task<PagedResult<StudentGradeDto>> ListPublishedForStudentAsync(Guid studentId, int page, int pageSize, CancellationToken cancellationToken);
}
