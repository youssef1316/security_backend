using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Enrolments;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;

namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Port for the Students Admin: offering and student lookups, and enrolments. Writes only change tracked state and do NOT
/// save; the service saves once with the audit row. Reads are projections that never carry email, hash or stamp.
/// </summary>
public interface IEnrolmentGateway
{
    /// <summary>
    /// Takes the SAME per-offering, transaction-scoped lock as <see cref="IStaffAssignmentGateway.LockOfferingMembershipAsync"/>
    /// (D59), so "enrol a student" and "assign staff" on one offering cannot both pass the no-self-grading check (D44). Needs an open transaction.
    /// </summary>
    Task LockOfferingMembershipAsync(Guid offeringId, CancellationToken cancellationToken);

    /// <summary>All offerings whose course is not deleted: code, title, year, term. Newest academic year first.</summary>
    Task<PagedResult<StudentsAdminOfferingDto>> ListOfferingsAsync(int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>True when the offering exists and its course is not deleted.</summary>
    Task<bool> OfferingExistsAsync(Guid offeringId, CancellationToken cancellationToken);

    /// <summary>
    /// Active people who hold the valid global Student role and no Students Admin / System Admin role. Matches
    /// <paramref name="search"/> against name or university id only (never email).
    /// </summary>
    Task<PagedResult<StudentLookupEntryDto>> SearchStudentsAsync(string? search, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>The user (not deleted) with the global roles valid now, or null.</summary>
    Task<StudentTarget?> FindTargetAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>True when the user holds a valid course-scope TA, Lecturer or CourseDirector row on the offering (D44).</summary>
    Task<bool> HasStaffRoleAsync(Guid userId, Guid offeringId, CancellationToken cancellationToken);

    /// <summary>True when the student already has an enrolment row (any status) on the offering.</summary>
    Task<bool> EnrolmentExistsAsync(Guid studentId, Guid offeringId, CancellationToken cancellationToken);

    /// <summary>Tracked, not saved.</summary>
    void AddEnrolment(Enrolment enrolment);

    /// <summary>The offering of the enrolment (not tracked), or null when there is no such enrolment.</summary>
    Task<Guid?> FindEnrolmentOfferingAsync(Guid enrolmentId, CancellationToken cancellationToken);

    /// <summary>The enrolment as a TRACKED entity (so a status change is saved), or null.</summary>
    Task<Enrolment?> FindEnrolmentAsync(Guid enrolmentId, CancellationToken cancellationToken);

    /// <summary>One enrolment as a DTO (name, university id, status), or null.</summary>
    Task<EnrolmentDto?> GetEnrolmentAsync(Guid enrolmentId, CancellationToken cancellationToken);

    /// <summary>Enrolments of the offering (optionally one status), ordered by student name.</summary>
    Task<PagedResult<EnrolmentDto>> ListEnrolmentsAsync(Guid offeringId, EnrolmentStatus? status, int page, int pageSize, CancellationToken cancellationToken);
}
