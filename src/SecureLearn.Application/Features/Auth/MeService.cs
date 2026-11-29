using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Features.Auth;

/// <summary>The signed-in user's own profile, password and sessions. Always acts on <see cref="ICurrentUser"/>, never on a client-sent id.</summary>
public sealed class MeService(
    IAccountGateway accounts,
    ISessionGateway sessions,
    IAuditLogger audit,
    ICurrentUser currentUser)
{
    public async Task<Result<MeDto>> GetMeAsync(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Result<MeDto>.Fail(Errors.Unauthorized());
        }

        var account = await accounts.FindByIdAsync(userId, cancellationToken);
        if (account is null || !account.IsActive)
        {
            return Result<MeDto>.Fail(Errors.Unauthorized());
        }

        var roles = await accounts.GetRoleAssignmentsAsync(userId, cancellationToken);
        return Result<MeDto>.Ok(new MeDto(
            account.Id, account.Email, account.FullName, roles, account.MustChangePassword, account.DepartmentId, account.DepartmentName));
    }

    public async Task<Result> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } userId)
        {
            return Result.Fail(Errors.Unauthorized());
        }

        var changed = await accounts.ChangePasswordAsync(userId, request.CurrentPassword ?? string.Empty, request.NewPassword ?? string.Empty, cancellationToken);
        if (!changed.IsSuccess)
        {
            return changed;
        }

        // The security stamp changed, so every other session is dead: revoke them now instead of waiting for the
        // 1-minute stamp check. The current session gets a fresh ticket and carries on.
        var revoked = await sessions.RevokeAllExceptAsync(userId, currentUser.SessionId, cancellationToken);
        await sessions.RefreshSignInAsync(userId, cancellationToken);

        await audit.WriteNowAsync(new AuditEntry(AuditActions.PasswordChange, userId, "user", userId.ToString()), cancellationToken);
        if (revoked > 0)
        {
            await audit.WriteNowAsync(
                new AuditEntry(AuditActions.SessionRevoke, userId, "user", userId.ToString(),
                    new Dictionary<string, object?> { ["reason"] = "password_change", ["count"] = revoked }),
                cancellationToken);
        }

        return Result.Ok();
    }

    public async Task<Result<IReadOnlyList<SessionDto>>> ListSessionsAsync(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Result<IReadOnlyList<SessionDto>>.Fail(Errors.Unauthorized());
        }

        var list = await sessions.ListActiveAsync(userId, currentUser.SessionId, cancellationToken);
        return Result<IReadOnlyList<SessionDto>>.Ok(list);
    }

    public async Task<Result> RevokeSessionAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Result.Fail(Errors.Unauthorized());
        }

        // Someone else's session id answers exactly like an unknown id (no way to probe other users' sessions).
        if (!await sessions.RevokeAsync(userId, sessionId, cancellationToken))
        {
            return Result.Fail(Errors.NotFound("session.not_found"));
        }

        await audit.WriteNowAsync(new AuditEntry(AuditActions.SessionRevoke, userId, "session", sessionId.ToString()), cancellationToken);
        return Result.Ok();
    }
}
