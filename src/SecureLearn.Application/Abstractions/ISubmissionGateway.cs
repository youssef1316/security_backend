using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Submissions;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Port for submissions. Staff reads are scoped by the offering and the assignment (an id of another offering is not found,
/// the IDOR rule). Student reads are scoped by the student: another student's submission is simply not found. Writes only
/// change tracked state; the service saves once together with the audit row.
/// </summary>
public interface ISubmissionGateway
{
    void Add(Submission submission);

    /// <summary>The assignment, or null when it is not in this offering (or is deleted).</summary>
    Task<SubmissionTarget?> FindTargetAsync(Guid offeringId, Guid assignmentId, CancellationToken cancellationToken);

    /// <summary>
    /// Takes a transaction-scoped lock for (assignment, student), so two submits of the same student queue up and the attempt
    /// number cannot collide. Needs an open transaction; released at commit or rollback.
    /// </summary>
    Task LockAttemptsAsync(Guid assignmentId, Guid studentId, CancellationToken cancellationToken);

    /// <summary>The next attempt number: the highest so far plus one (1 for the first submission). Call it under the lock.</summary>
    Task<int> NextAttemptNoAsync(Guid assignmentId, Guid studentId, CancellationToken cancellationToken);

    /// <summary>The student's own submissions, newest first. Only offerings with an active or completed enrolment count (D43).</summary>
    Task<PagedResult<StudentSubmissionDto>> ListForStudentAsync(Guid studentId, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>The file of the student's OWN submission, or null (not theirs, not found, or the enrolment is withdrawn).</summary>
    Task<SubmissionFile?> FindStudentFileAsync(Guid studentId, Guid submissionId, CancellationToken cancellationToken);

    /// <summary>The submissions of one assignment of the offering, with their grades (drafts included), by student name then attempt.</summary>
    Task<PagedResult<StaffSubmissionDto>> ListForStaffAsync(Guid offeringId, Guid assignmentId, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>The file of a submission that belongs to this offering, or null.</summary>
    Task<SubmissionFile?> FindStaffFileAsync(Guid offeringId, Guid submissionId, CancellationToken cancellationToken);
}
