using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Features.Admin;

/// <summary>
/// System Admin use cases on global roles. Only CourseDirector, StudentsAdmin and SystemAdmin can be assigned or revoked
/// here (<see cref="AdminRoles.Assignable"/>). The system must never end with zero active System Admins.
/// </summary>
public sealed class AdminRoleService(
    IAdminAccountGateway accounts,
    ISessionGateway sessions,
    IAuditLogger audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser)
{
    public async Task<Result<AdminUserDto>> AssignAsync(Guid userId, AssignRoleRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<AdminUserDto>.Fail(Errors.Unauthorized());
        }

        var role = request.Role?.Trim() ?? string.Empty;
        if (!AdminRoles.Assignable.Contains(role))
        {
            return Result<AdminUserDto>.Fail(NotAssignable());
        }

        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var state = await accounts.FindAsync(userId, cancellationToken);
        if (state is null)
        {
            return Result<AdminUserDto>.Fail(UserNotFound());
        }

        if (!state.IsActive)
        {
            return Result<AdminUserDto>.Fail(Errors.Conflict("user.inactive", "A deactivated account cannot be given a role. Reactivate it first."));
        }

        var before = await GlobalRolesAsync(userId, cancellationToken);
        switch (await accounts.AssignGlobalRoleAsync(userId, role, actorId, cancellationToken))
        {
            case RoleAssignOutcome.AlreadyHeld:
                return Result<AdminUserDto>.Fail(Errors.Conflict("role.already_assigned", "The user already has this role."));
            case RoleAssignOutcome.RoleMissing:
                return Result<AdminUserDto>.Fail(Errors.NotFound("role.not_found", "The role was not found."));
        }

        audit.Add(new AuditEntry(
            AuditActions.RoleAssign, actorId, "user", userId.ToString(),
            new Dictionary<string, object?> { ["globalRoles"] = before.Append(role).Order(StringComparer.Ordinal).ToArray() },
            new Dictionary<string, object?> { ["globalRoles"] = before }));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result<AdminUserDto>.Ok((await accounts.GetAsync(userId, cancellationToken))!);
    }

    public async Task<Result> RevokeAsync(Guid userId, string? roleName, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } actorId)
        {
            return Result.Fail(Errors.Unauthorized());
        }

        var role = roleName?.Trim() ?? string.Empty;
        if (!AdminRoles.Assignable.Contains(role))
        {
            return Result.Fail(NotAssignable());
        }

        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var target = await accounts.FindAsync(userId, cancellationToken);
        if (target is null)
        {
            return Result.Fail(UserNotFound());
        }

        // Serialise with every other "last System Admin" decision (a second admin revoking at the same moment).
        if (role == RoleNames.SystemAdmin)
        {
            await accounts.LockSystemAdminChangesAsync(cancellationToken);
        }

        if (!await accounts.HoldsGlobalRoleAsync(userId, role, cancellationToken))
        {
            return Result.Fail(Errors.NotFound("role.not_assigned", "The user does not have this role."));
        }

        // If no OTHER active System Admin exists, removing this one (your own role or someone else's) would leave the
        // system without any. A deactivated holder is not an active admin, so removing theirs changes nothing.
        if (role == RoleNames.SystemAdmin
            && target.IsActive
            && await accounts.CountActiveSystemAdminsAsync(userId, cancellationToken) == 0)
        {
            return Result.Fail(Errors.Conflict(
                "role.last_system_admin",
                userId == actorId
                    ? "You cannot remove your own System Admin role: you are the last active System Admin."
                    : "The system must keep at least one active System Admin."));
        }

        var before = await GlobalRolesAsync(userId, cancellationToken);
        if (!await accounts.RevokeGlobalRoleAsync(userId, role, cancellationToken))
        {
            return Result.Fail(Errors.NotFound("role.not_assigned", "The user does not have this role."));
        }

        // Losing a privileged role must take effect now, not at the next 1-minute stamp check: end the user's sessions
        // (the gateway already renewed the security stamp).
        var revoked = await sessions.RevokeAllExceptAsync(userId, null, cancellationToken);

        var oldValues = new Dictionary<string, object?> { ["globalRoles"] = before };
        var newValues = new Dictionary<string, object?> { ["globalRoles"] = before.Where(r => r != role).ToArray() };

        // D54 (fail closed): a former Course Director must not stay linked to the offerings they ran. The S5 check needs
        // BOTH course_director_id AND a valid course-scope CourseDirector row, so ending the rows is enough.
        if (role == RoleNames.CourseDirector)
        {
            var ended = await accounts.RevokeCourseDirectorScopeRolesAsync(userId, cancellationToken);
            if (ended.Length > 0)
            {
                oldValues["courseDirectorOfferings"] = ended.Select(id => id.ToString()).Order(StringComparer.Ordinal).ToArray();
                newValues["courseDirectorOfferings"] = Array.Empty<string>();
            }
        }

        audit.Add(new AuditEntry(AuditActions.RoleRevoke, actorId, "user", userId.ToString(), newValues, oldValues));
        if (revoked > 0)
        {
            audit.Add(new AuditEntry(
                AuditActions.SessionRevoke, actorId, "user", userId.ToString(),
                new Dictionary<string, object?> { ["reason"] = "role_revoked", ["count"] = revoked }));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Ok();
    }

    private async Task<string[]> GlobalRolesAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await accounts.GetAsync(userId, cancellationToken);
        return user is null
            ? []
            : user.Roles.Where(r => r.ScopeType == "global").Select(r => r.Role).Order(StringComparer.Ordinal).ToArray();
    }

    private static Error NotAssignable() => Errors.Validation(
        "role.not_assignable",
        "Only CourseDirector, StudentsAdmin and SystemAdmin can be assigned or revoked here.",
        new Dictionary<string, string[]>(StringComparer.Ordinal) { ["role"] = ["'Role' must be one of: CourseDirector, StudentsAdmin, SystemAdmin."] });

    private static Error UserNotFound() => Errors.NotFound("user.not_found", "The user was not found.");
}
