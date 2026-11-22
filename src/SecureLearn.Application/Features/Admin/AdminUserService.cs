using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Admin;

/// <summary>
/// System Admin use cases on accounts: list, create, patch (profile, deactivate / reactivate) and force-logout.
/// Every write runs inside one transaction and one SaveChanges together with its audit row (BACKEND_RULES section 4, 11).
/// </summary>
public sealed class AdminUserService(
    IAdminAccountGateway accounts,
    ISessionGateway sessions,
    IAuditLogger audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock)
{
    public async Task<Result<PagedResult<AdminUserDto>>> ListAsync(ListUsersQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var search = string.IsNullOrWhiteSpace(query.Q) ? null : query.Q.Trim();
        var page = await accounts.ListAsync(
            search, PagedResult<AdminUserDto>.ClampPage(query.Page), PagedResult<AdminUserDto>.ClampPageSize(query.PageSize), cancellationToken);
        return Result<PagedResult<AdminUserDto>>.Ok(page);
    }

    public async Task<Result<CreatedUserDto>> CreateAsync(CreateUserRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<CreatedUserDto>.Fail(Errors.Unauthorized());
        }

        var marker = string.IsNullOrWhiteSpace(request.Role) ? null : request.Role.Trim();
        if (marker is not null && !AdminRoles.Markers.Contains(marker))
        {
            // The validator already refuses this; kept as the rule's second line of defence.
            return Result<CreatedUserDto>.Fail(Errors.Validation(
                "role.not_assignable", "That role cannot be given when an account is created.",
                new Dictionary<string, string[]>(StringComparer.Ordinal) { ["role"] = ["'Role' must be one of: Student, TA, Lecturer."] }));
        }

        var expiresAt = clock.UtcNow + TemporaryPasswordPolicy.Lifetime;
        var account = new NewAccount(
            request.Email!.Trim(), request.FullName!.Trim(), request.UniversityId?.Trim(), request.DepartmentId, marker);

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

    public async Task<Result<AdminUserDto>> UpdateAsync(Guid userId, UpdateUserRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<AdminUserDto>.Fail(Errors.Unauthorized());
        }

        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var state = await accounts.FindAsync(userId, cancellationToken);
        if (state is null)
        {
            return Result<AdminUserDto>.Fail(Errors.NotFound("user.not_found", "The user was not found."));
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
    public async Task<Result<TemporaryPasswordDto>> ResetTemporaryPasswordAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } actorId)
        {
            return Result<TemporaryPasswordDto>.Fail(Errors.Unauthorized());
        }

        if (userId == actorId)
        {
            return Result<TemporaryPasswordDto>.Fail(Errors.Conflict(
                "user.self_reset", "You cannot reset your own password here. Use the change-password feature, or ask another System Admin."));
        }

        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var state = await accounts.FindAsync(userId, cancellationToken);
        if (state is null)
        {
            return Result<TemporaryPasswordDto>.Fail(Errors.NotFound("user.not_found", "The user was not found."));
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

    public async Task<Result<SessionsRevokedDto>> RevokeSessionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } actorId)
        {
            return Result<SessionsRevokedDto>.Fail(Errors.Unauthorized());
        }

        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        if (await accounts.FindAsync(userId, cancellationToken) is null)
        {
            return Result<SessionsRevokedDto>.Fail(Errors.NotFound("user.not_found", "The user was not found."));
        }

        var count = await sessions.RevokeAllExceptAsync(userId, null, cancellationToken);
        audit.Add(new AuditEntry(
            AuditActions.SessionRevoke, actorId, "user", userId.ToString(),
            new Dictionary<string, object?> { ["reason"] = "admin_revoke", ["count"] = count }));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result<SessionsRevokedDto>.Ok(new SessionsRevokedDto(count));
    }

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
