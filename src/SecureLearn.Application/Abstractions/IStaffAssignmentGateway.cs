using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Staff;

namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Port for TA / Lecturer assignments on one offering (course-scope <c>user_roles</c> rows) and the staff directory.
/// Writes only change tracked state and do NOT save; the service saves once with the audit row.
/// </summary>
public interface IStaffAssignmentGateway
{
    /// <summary>Takes a transaction-scoped lock for the offering, so "assign staff" and "enrol a student" (S8) cannot both pass the no-self-grading check at once. Needs an open transaction.</summary>
    Task LockOfferingMembershipAsync(Guid offeringId, CancellationToken cancellationToken);

    /// <summary>TA / Lecturer rows valid now on the offering, ordered by name then role.</summary>
    Task<IReadOnlyList<StaffMemberDto>> ListCurrentAsync(Guid offeringId, CancellationToken cancellationToken);

    /// <summary>The user (not deleted) with the global roles valid now, or null.</summary>
    Task<StaffTarget?> FindTargetAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>True when the user has an ACTIVE or COMPLETED enrolment on the offering (D44).</summary>
    Task<bool> HasLiveEnrolmentAsync(Guid userId, Guid offeringId, CancellationToken cancellationToken);

    /// <summary>Adds the course-scope row (or reinstates an ended one) valid from now until <paramref name="validUntil"/>. Tracked, not saved.</summary>
    Task<StaffAssignOutcome> AssignAsync(Guid userId, string role, Guid offeringId, Guid assignedBy, DateTimeOffset? validUntil, CancellationToken cancellationToken);

    /// <summary>Ends the row now (<c>valid_until = now</c>, the row stays). False when the person holds no valid row for that role. Tracked, not saved.</summary>
    Task<bool> RevokeAsync(Guid userId, string role, Guid offeringId, CancellationToken cancellationToken);

    /// <summary>
    /// Active people who hold the valid global marker role (TA or Lecturer, or either when <paramref name="role"/> is null) and
    /// no Students Admin / System Admin role. Matches <paramref name="search"/> against name or university id only (never email).
    /// </summary>
    Task<PagedResult<StaffDirectoryEntryDto>> SearchDirectoryAsync(string? role, string? search, int page, int pageSize, CancellationToken cancellationToken);
}
