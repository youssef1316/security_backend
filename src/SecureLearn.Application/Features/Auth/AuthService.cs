using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Features.Auth;

/// <summary>Login and logout. Every login failure looks the same to the caller; the real reason only goes to the logs.</summary>
public sealed class AuthService(
    IAccountGateway accounts,
    ISessionGateway sessions,
    ILoginAttemptRecorder attempts,
    IAuditLogger audit,
    ICurrentUser currentUser)
{
    public const string GenericFailureCode = "auth.invalid_credentials";
    public const string GenericFailureMessage = "Invalid email or password.";

    public async Task<Result<MeDto>> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var email = (request.Email ?? string.Empty).Trim();
        var password = request.Password ?? string.Empty;

        var account = await accounts.FindByEmailAsync(email, cancellationToken);
        string? failure;
        string? auditReason = null;
        if (account is null)
        {
            // Spend the time of a real check so "no such user" cannot be told apart by response time.
            accounts.SimulatePasswordCheck(password);
            failure = "unknown_user";
        }
        else if (!account.IsActive)
        {
            accounts.SimulatePasswordCheck(password);
            failure = "inactive";
        }
        else
        {
            var check = await accounts.CheckPasswordAsync(account.Id, password, cancellationToken);
            failure = check switch
            {
                PasswordCheck.Succeeded => null,
                PasswordCheck.LockedOut => "locked_out",
                // Wrong password, and also "right password but a temporary one past its expiry": login_attempts keeps
                // the guide's reason list, so both are "bad_password". The audit row carries the precise reason (D61).
                _ => "bad_password",
            };
            if (check == PasswordCheck.TemporaryPasswordExpired)
            {
                auditReason = "temp_password_expired";
            }
        }

        if (failure is not null)
        {
            await attempts.RecordFailureAsync(email, failure, cancellationToken);
            await audit.WriteNowAsync(
                new AuditEntry(AuditActions.LoginFailed, account?.Id, account is null ? null : "user", account?.Id.ToString(),
                    new Dictionary<string, object?> { ["reason"] = auditReason ?? failure }),
                cancellationToken);
            return Result<MeDto>.Fail(new Error(GenericFailureCode, GenericFailureMessage, ErrorKind.Unauthorized));
        }

        await sessions.SignInAsync(account!.Id, cancellationToken);
        await attempts.RecordSuccessAsync(email, cancellationToken);
        await audit.WriteNowAsync(
            new AuditEntry(AuditActions.LoginSucceeded, account.Id, "user", account.Id.ToString()), cancellationToken);

        var roles = await accounts.GetRoleAssignmentsAsync(account.Id, cancellationToken);
        return Result<MeDto>.Ok(new MeDto(account.Id, account.Email, account.FullName, roles, account.MustChangePassword));
    }

    public async Task<Result> LogoutAsync(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Result.Fail(Errors.Unauthorized());
        }

        await sessions.SignOutAsync(cancellationToken);
        await audit.WriteNowAsync(new AuditEntry(AuditActions.Logout, userId, "user", userId.ToString()), cancellationToken);
        return Result.Ok();
    }
}
