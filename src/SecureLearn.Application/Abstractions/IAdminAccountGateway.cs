using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Admin;

namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Port for the System Admin's account management (Identity + user_roles). Implemented in Infrastructure.
/// <para>Reads project to DTOs and never carry the password hash, security stamp or tokens.</para>
/// <para>Writes only change tracked state and do NOT save, with one exception: <see cref="CreateAsync"/> must save the
/// new user (Identity does). The service wraps every write use case in an <see cref="IUnitOfWork"/> transaction and
/// saves once, together with the audit row.</para>
/// </summary>
public interface IAdminAccountGateway
{
    /// <summary>One page of accounts (not deleted), newest first. <paramref name="search"/> matches email, name or university id.</summary>
    Task<PagedResult<AdminUserDto>> ListAsync(string? search, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>
    /// Same page as <see cref="ListAsync"/>, but ONLY student accounts (see <see cref="IsStudentAccountAsync"/>): the
    /// Students Admin's view (D101).
    /// </summary>
    Task<PagedResult<AdminUserDto>> ListStudentAccountsAsync(string? search, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>
    /// True when the user (not deleted, active or not) holds the GLOBAL Student role right now and NO other role of any
    /// kind: no TA / Lecturer / CourseDirector / StudentsAdmin / SystemAdmin, global or course-scoped, and no such row that
    /// has not ended yet (a row that starts in the future counts, so a pending staff grant is never mistaken for a student).
    /// </summary>
    Task<bool> IsStudentAccountAsync(Guid userId, CancellationToken cancellationToken);

    Task<AdminUserDto?> GetAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The account's current editable facts, or null when it does not exist (or is soft-deleted).</summary>
    Task<AdminAccountState?> FindAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Creates an active account with a random temporary password (generated here, hashed by Identity, flagged
    /// "must change" until <paramref name="temporaryPasswordExpiresAt"/>) and, if given, the global marker role. The raw
    /// password is returned once. Conflict when the email or university id is already used (also by a deleted account);
    /// Validation when the department does not exist.
    /// </summary>
    Task<Result<CreatedAccount>> CreateAsync(NewAccount account, Guid assignedBy, DateTimeOffset temporaryPasswordExpiresAt, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the user's password with a new random temporary one, sets "must change" until
    /// <paramref name="expiresAt"/>, renews the security stamp and clears any lockout. Returns the RAW password once.
    /// Tracked, not saved.
    /// </summary>
    Task<string> SetTemporaryPasswordAsync(Guid userId, DateTimeOffset expiresAt, CancellationToken cancellationToken);

    /// <summary>Changes the profile fields (tracked, not saved). Conflict when the university id belongs to someone else.</summary>
    Task<Result> UpdateProfileAsync(Guid userId, string fullName, string? universityId, Guid? departmentId, CancellationToken cancellationToken);

    /// <summary>Moves the profile to the (existing, not deleted) department. Tracked, not saved. The caller has already checked that the department exists.</summary>
    Task SetDepartmentAsync(Guid userId, Guid departmentId, CancellationToken cancellationToken);

    /// <summary>Turns the account on or off (tracked, not saved). Deactivating also renews the security stamp.</summary>
    Task SetActiveAsync(Guid userId, bool isActive, CancellationToken cancellationToken);

    /// <summary>Takes a transaction-scoped lock so two admin changes cannot both pass the "last System Admin" check. Needs an open transaction.</summary>
    Task LockSystemAdminChangesAsync(CancellationToken cancellationToken);

    /// <summary>Active, not deleted users who hold a valid global SystemAdmin role right now, optionally leaving one user out.</summary>
    Task<int> CountActiveSystemAdminsAsync(Guid? excludingUserId, CancellationToken cancellationToken);

    /// <summary>True when the user holds the global role right now.</summary>
    Task<bool> HoldsGlobalRoleAsync(Guid userId, string role, CancellationToken cancellationToken);

    /// <summary>
    /// Adds the global role (or reinstates a revoked row) and, when a role was really given, renews the user's security stamp
    /// so the new role is picked up at the next stamp check instead of the next login (D106). Tracked, not saved.
    /// </summary>
    Task<RoleAssignOutcome> AssignGlobalRoleAsync(Guid userId, string role, Guid assignedBy, CancellationToken cancellationToken);

    /// <summary>
    /// Ends every course-scope CourseDirector row of the user that is valid now (<c>valid_until = now</c>, rows stay) and
    /// returns the offering ids they covered. Called when the global CourseDirector role is revoked or the account is
    /// deactivated, so a former director is no longer "linked" to the offerings they ran (D47, amended by D54). Tracked, not saved.
    /// </summary>
    Task<Guid[]> RevokeCourseDirectorScopeRolesAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Ends every course-scope row of <paramref name="role"/> (e.g. Lecturer) that is valid now (<c>valid_until = now</c>, rows stay)
    /// and returns the offering ids they covered. Called when the global marker is revoked (fail closed, like
    /// <see cref="RevokeCourseDirectorScopeRolesAsync"/>). Tracked, not saved.
    /// </summary>
    Task<Guid[]> RevokeCourseScopeRolesAsync(Guid userId, string role, CancellationToken cancellationToken);

    /// <summary>Ends the global role now (<c>valid_until = now</c>, the row stays) and renews the security stamp. False when not held. Tracked, not saved.</summary>
    Task<bool> RevokeGlobalRoleAsync(Guid userId, string role, CancellationToken cancellationToken);

    /// <summary>
    /// True when the user is <c>course_director_id</c> of any offering whose course is not deleted and whose end date is
    /// <paramref name="today"/> or later (the offering must be handed over before the account can be deleted).
    /// </summary>
    Task<bool> DirectsActiveOfferingAsync(Guid userId, DateOnly today, CancellationToken cancellationToken);

    /// <summary>
    /// Ends EVERY role row of the user that has not ended yet (global and course-scope, <c>valid_until = now</c>, rows stay for
    /// history) and returns what was ended, for the audit. Tracked, not saved.
    /// </summary>
    Task<IReadOnlyList<EndedRole>> RevokeAllRolesAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Soft-deletes the account: <c>deleted_at = now</c>, inactive, security stamp renewed. Email and university id are
    /// untouched and stay unique (they are never reused). Tracked, not saved.
    /// </summary>
    Task MarkDeletedAsync(Guid userId, CancellationToken cancellationToken);
}
