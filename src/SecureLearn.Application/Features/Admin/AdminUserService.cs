using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Admin;

/// <summary>
/// System Admin use cases on accounts: list, create, patch (profile, deactivate / reactivate) and force-logout.
/// Every write runs inside one transaction and one SaveChanges together with its audit row (BACKEND_RULES section 4, 11).
/// <para>The Students Admin gets the SAME use cases for STUDENT accounts only (D101): the <c>*StudentAccount*</c> methods
/// below run the same code with <see cref="Scope.Students"/>, which (a) always gives the global Student marker at creation
/// and (b) answers one and the same <c>404 student_account.not_found</c> for any target that is not a student account
/// (unknown, deleted, staff, admin, or the caller), so the routes cannot be used to probe other accounts.</para>
/// </summary>
public sealed class AdminUserService(
    IAdminAccountGateway accounts,
    ISessionGateway sessions,
    IAuditLogger audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock)
{
    /// <summary>Which accounts a use case may touch: any account (System Admin) or student accounts only (Students Admin).</summary>
    private enum Scope
    {
        AnyAccount,
        Students,
    }

    public Task<Result<PagedResult<AdminUserDto>>> ListAsync(ListUsersQuery query, CancellationToken cancellationToken) =>
        ListCoreAsync(query, Scope.AnyAccount, cancellationToken);

    /// <summary>Students Admin: the same page as <see cref="ListAsync"/>, but only student accounts.</summary>
    public Task<Result<PagedResult<AdminUserDto>>> ListStudentAccountsAsync(ListUsersQuery query, CancellationToken cancellationToken) =>
        ListCoreAsync(query, Scope.Students, cancellationToken);

    private async Task<Result<PagedResult<AdminUserDto>>> ListCoreAsync(ListUsersQuery query, Scope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var search = string.IsNullOrWhiteSpace(query.Q) ? null : query.Q.Trim();
        var pageNumber = PagedResult<AdminUserDto>.ClampPage(query.Page);
        var pageSize = PagedResult<AdminUserDto>.ClampPageSize(query.PageSize);
        var page = scope == Scope.Students
            ? await accounts.ListStudentAccountsAsync(search, pageNumber, pageSize, cancellationToken)
            : await accounts.ListAsync(search, pageNumber, pageSize, cancellationToken);
        return Result<PagedResult<AdminUserDto>>.Ok(page);
    }

    public Task<Result<CreatedUserDto>> CreateAsync(CreateUserRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var marker = string.IsNullOrWhiteSpace(request.Role) ? null : request.Role.Trim();
        if (marker is not null && !AdminRoles.Markers.Contains(marker))
        {
            // The validator already refuses this; kept as the rule's second line of defence.
            return Task.FromResult(Result<CreatedUserDto>.Fail(Errors.Validation(
                "role.not_assignable", "That role cannot be given when an account is created.",
                new Dictionary<string, string[]>(StringComparer.Ordinal) { ["role"] = ["'Role' must be one of: Student, TA, Lecturer."] })));
        }

        return CreateCoreAsync(request.Email, request.FullName, request.UniversityId, request.DepartmentId, marker, cancellationToken);
    }

    /// <summary>Students Admin: creates a STUDENT account. The role is not part of the request; the server always gives the global Student marker.</summary>
    public Task<Result<CreatedUserDto>> CreateStudentAccountAsync(CreateStudentAccountRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return CreateCoreAsync(request.Email, request.FullName, request.UniversityId, request.DepartmentId, RoleNames.Student, cancellationToken);
    }

    private async Task<Result<CreatedUserDto>> CreateCoreAsync(
        string? email, string? fullName, string? universityId, Guid? departmentId, string? marker, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } actorId)
        {
            return Result<CreatedUserDto>.Fail(Errors.Unauthorized());
        }

        var expiresAt = clock.UtcNow + TemporaryPasswordPolicy.Lifetime;
        var account = new NewAccount(email!.Trim(), fullName!.Trim(), universityId?.Trim(), departmentId, marker);

        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var created = await accounts.CreateAsync(account, actorId, expiresAt, cancellationToken);
        if (!created.IsSuccess)
        {
            return Result<CreatedUserDto>.Fail(created.Error!);
        }

        var userId = created.Value!.UserId;

        // The temporary password is deliberately NOT part of the audit entry (and the audit redactor would drop any
        // field with "password" in its name anyway).
        audit.Add(new AuditEntry(
            AuditActions.UserCreate, actorId, "user", userId.ToString(),
            new Dictionary<string, object?>
            {
                ["email"] = account.Email,
                ["fullName"] = account.FullName,
                ["universityId"] = account.UniversityId,
                ["departmentId"] = account.DepartmentId,
                ["isActive"] = true,
                ["globalRoles"] = marker is null ? Array.Empty<string>() : new[] { marker },
                ["mustChange"] = true,
                ["expiresAt"] = expiresAt,
            }));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var dto = await accounts.GetAsync(userId, cancellationToken);
        return Result<CreatedUserDto>.Ok(new CreatedUserDto(dto!, created.Value.TemporaryPassword, expiresAt));
    }

    public Task<Result<AdminUserDto>> UpdateAsync(Guid userId, UpdateUserRequest request, CancellationToken cancellationToken) =>
        UpdateCoreAsync(userId, request, Scope.AnyAccount, cancellationToken);

    /// <summary>Students Admin: patch / deactivate / reactivate, for a student account only (else 404 <c>student_account.not_found</c>).</summary>
    public Task<Result<AdminUserDto>> UpdateStudentAccountAsync(Guid userId, UpdateUserRequest request, CancellationToken cancellationToken) =>
        UpdateCoreAsync(userId, request, Scope.Students, cancellationToken);

    private async Task<Result<AdminUserDto>> UpdateCoreAsync(Guid userId, UpdateUserRequest request, Scope scope, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<AdminUserDto>.Fail(Errors.Unauthorized());
        }

        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var state = await FindTargetAsync(userId, actorId, scope, cancellationToken);
        if (state is null)
        {
            return Result<AdminUserDto>.Fail(NotFound(scope));
        }

        var profileChanged = ProfileChanges(state, request, out var fullName, out var universityId, out var departmentId);
        if (profileChanged)
        {
            var updated = await accounts.UpdateProfileAsync(userId, fullName, universityId, departmentId, cancellationToken);
            if (!updated.IsSuccess)
            {
                return Result<AdminUserDto>.Fail(updated.Error!);
            }

            audit.Add(new AuditEntry(
                AuditActions.UserUpdate, actorId, "user", userId.ToString(),
                new Dictionary<string, object?> { ["fullName"] = fullName, ["universityId"] = universityId, ["departmentId"] = departmentId },
                new Dictionary<string, object?> { ["fullName"] = state.FullName, ["universityId"] = state.UniversityId, ["departmentId"] = state.DepartmentId }));
        }

        if (request.IsActive is { } wantActive && wantActive != state.IsActive)
        {
            var failure = wantActive
                ? await ReactivateAsync(userId, actorId, cancellationToken)
                : await DeactivateAsync(userId, actorId, cancellationToken);
            if (failure is not null)
            {
                return Result<AdminUserDto>.Fail(failure);
            }
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result<AdminUserDto>.Ok((await accounts.GetAsync(userId, cancellationToken))!);
    }

    /// <summary>
    /// System Admin issues a new random temporary password: the old password stops working, every session of the
    /// target ends, the security stamp and any lockout are reset, and the user must change the new password at login (D63).
    /// Refused for the caller's own account (409): an admin who forgot their password must ask another admin.
    /// </summary>
    public Task<Result<TemporaryPasswordDto>> ResetTemporaryPasswordAsync(Guid userId, CancellationToken cancellationToken) =>
        ResetCoreAsync(userId, Scope.AnyAccount, cancellationToken);

    /// <summary>Students Admin: the same reset for a student account only (else 404 <c>student_account.not_found</c>, also for the caller's own id).</summary>
    public Task<Result<TemporaryPasswordDto>> ResetStudentTemporaryPasswordAsync(Guid userId, CancellationToken cancellationToken) =>
        ResetCoreAsync(userId, Scope.Students, cancellationToken);

    private async Task<Result<TemporaryPasswordDto>> ResetCoreAsync(Guid userId, Scope scope, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } actorId)
        {
            return Result<TemporaryPasswordDto>.Fail(Errors.Unauthorized());
        }

        // In the students scope the caller is never a student account, so their own id ends in the shared 404 below.
        if (scope == Scope.AnyAccount && userId == actorId)
        {
            return Result<TemporaryPasswordDto>.Fail(Errors.Conflict(
                "user.self_reset", "You cannot reset your own password here. Use the change-password feature, or ask another System Admin."));
        }

        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var state = await FindTargetAsync(userId, actorId, scope, cancellationToken);
        if (state is null)
        {
            return Result<TemporaryPasswordDto>.Fail(NotFound(scope));
        }

        if (!state.IsActive)
        {
            return Result<TemporaryPasswordDto>.Fail(Errors.Conflict("user.inactive", "A deactivated account cannot get a new password. Reactivate it first."));
        }

        var expiresAt = clock.UtcNow + TemporaryPasswordPolicy.Lifetime;
        var password = await accounts.SetTemporaryPasswordAsync(userId, expiresAt, cancellationToken);
        var revoked = await sessions.RevokeAllExceptAsync(userId, null, cancellationToken);

        // Never the password; the field names avoid "password" because the audit redactor drops such names.
        audit.Add(new AuditEntry(
            AuditActions.UserPasswordReset, actorId, "user", userId.ToString(),
            new Dictionary<string, object?> { ["mustChange"] = true, ["expiresAt"] = expiresAt }));
        if (revoked > 0)
        {
            audit.Add(new AuditEntry(
                AuditActions.SessionRevoke, actorId, "user", userId.ToString(),
                new Dictionary<string, object?> { ["reason"] = "password_reset", ["count"] = revoked }));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result<TemporaryPasswordDto>.Ok(new TemporaryPasswordDto(userId, password, expiresAt));
    }

    public Task<Result<SessionsRevokedDto>> RevokeSessionsAsync(Guid userId, CancellationToken cancellationToken) =>
        RevokeSessionsCoreAsync(userId, Scope.AnyAccount, cancellationToken);

    /// <summary>Students Admin: force logout of a student account only (else 404 <c>student_account.not_found</c>).</summary>
    public Task<Result<SessionsRevokedDto>> RevokeStudentSessionsAsync(Guid userId, CancellationToken cancellationToken) =>
        RevokeSessionsCoreAsync(userId, Scope.Students, cancellationToken);

    private async Task<Result<SessionsRevokedDto>> RevokeSessionsCoreAsync(Guid userId, Scope scope, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } actorId)
        {
            return Result<SessionsRevokedDto>.Fail(Errors.Unauthorized());
        }

        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        if (await FindTargetAsync(userId, actorId, scope, cancellationToken) is null)
        {
            return Result<SessionsRevokedDto>.Fail(NotFound(scope));
        }

        var count = await sessions.RevokeAllExceptAsync(userId, null, cancellationToken);
        audit.Add(new AuditEntry(
            AuditActions.SessionRevoke, actorId, "user", userId.ToString(),
            new Dictionary<string, object?> { ["reason"] = "admin_revoke", ["count"] = count }));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result<SessionsRevokedDto>.Ok(new SessionsRevokedDto(count));
    }

    // The target of a write: any existing account for the System Admin; for the Students Admin only a student account that
    // is not the caller. Anything else is "not found" (null), so the answer never tells a staff account from a missing one.
    private async Task<AdminAccountState?> FindTargetAsync(Guid userId, Guid actorId, Scope scope, CancellationToken cancellationToken)
    {
        if (scope == Scope.Students && (userId == actorId || !await accounts.IsStudentAccountAsync(userId, cancellationToken)))
        {
            return null;
        }

        return await accounts.FindAsync(userId, cancellationToken);
    }

    private static Error NotFound(Scope scope) => scope == Scope.Students
        ? Errors.NotFound("student_account.not_found", "The student account was not found.")
        : Errors.NotFound("user.not_found", "The user was not found.");

    // Turns the account off, ends all its sessions and refuses to leave the system without an active System Admin.
    private async Task<Error?> DeactivateAsync(Guid userId, Guid actorId, CancellationToken cancellationToken)
    {
        await accounts.LockSystemAdminChangesAsync(cancellationToken);
        if (await accounts.HoldsGlobalRoleAsync(userId, RoleNames.SystemAdmin, cancellationToken)
            && await accounts.CountActiveSystemAdminsAsync(userId, cancellationToken) == 0)
        {
            return Errors.Conflict("user.last_system_admin", "The system must keep at least one active System Admin.");
        }

        await accounts.SetActiveAsync(userId, false, cancellationToken); // also renews the security stamp
        var revoked = await sessions.RevokeAllExceptAsync(userId, null, cancellationToken);

        // D54 (fail closed): the offerings this person directed lose their link too (course-scope CourseDirector rows end).
        var endedDirectorRows = await accounts.RevokeCourseDirectorScopeRolesAsync(userId, cancellationToken);

        audit.Add(new AuditEntry(
            AuditActions.UserDeactivate, actorId, "user", userId.ToString(),
            new Dictionary<string, object?> { ["isActive"] = false },
            new Dictionary<string, object?> { ["isActive"] = true }));
        if (endedDirectorRows.Length > 0)
        {
            audit.Add(new AuditEntry(
                AuditActions.RoleRevoke, actorId, "user", userId.ToString(),
                new Dictionary<string, object?> { ["courseDirectorOfferings"] = Array.Empty<string>(), ["reason"] = "deactivation" },
                new Dictionary<string, object?>
                {
                    ["courseDirectorOfferings"] = endedDirectorRows.Select(id => id.ToString()).Order(StringComparer.Ordinal).ToArray(),
                    ["reason"] = null,
                }));
        }

        if (revoked > 0)
        {
            audit.Add(new AuditEntry(
                AuditActions.SessionRevoke, actorId, "user", userId.ToString(),
                new Dictionary<string, object?> { ["reason"] = "deactivation", ["count"] = revoked }));
        }

        return null;
    }

    private async Task<Error?> ReactivateAsync(Guid userId, Guid actorId, CancellationToken cancellationToken)
    {
        await accounts.SetActiveAsync(userId, true, cancellationToken);
        audit.Add(new AuditEntry(
            AuditActions.UserReactivate, actorId, "user", userId.ToString(),
            new Dictionary<string, object?> { ["isActive"] = true },
            new Dictionary<string, object?> { ["isActive"] = false }));
        return null;
    }

    // Merges the patch into the stored values (null = leave as is). Returns true when something really changes.
    private static bool ProfileChanges(
        AdminAccountState state, UpdateUserRequest request,
        out string fullName, out string? universityId, out Guid? departmentId)
    {
        fullName = request.FullName?.Trim() ?? state.FullName;
        universityId = request.UniversityId?.Trim() ?? state.UniversityId;
        departmentId = request.DepartmentId ?? state.DepartmentId;

        return !string.Equals(fullName, state.FullName, StringComparison.Ordinal)
            || !string.Equals(universityId, state.UniversityId, StringComparison.Ordinal)
            || departmentId != state.DepartmentId;
    }
}
