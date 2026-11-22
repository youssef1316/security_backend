using System.Net;
using SecureLearn.Domain.Common;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Entities;

/// <summary>
/// One login try, successful or not (table <c>login_attempts</c>). Append-only and deliberately has no foreign key,
/// so attempts against unknown emails can be recorded too.
/// </summary>
public sealed class LoginAttempt
{
    public const int NormalizedEmailMaxLength = 256;
    public const int FailureReasonMaxLength = 50;

    public long Id { get; private set; }
    public string NormalizedEmail { get; private set; } = string.Empty;
    public IPAddress? IpAddress { get; private set; }
    public bool Succeeded { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset AttemptedAt { get; private set; }

    private LoginAttempt()
    {
    }

    public static LoginAttempt Success(string email, IPAddress? ipAddress, DateTimeOffset now) =>
        new()
        {
            NormalizedEmail = Normalize(email),
            IpAddress = ipAddress,
            Succeeded = true,
            AttemptedAt = now
        };

    /// <param name="reason">Short key such as <c>unknown_user</c>, <c>bad_password</c>, <c>locked_out</c>, <c>inactive</c>.</param>
    public static LoginAttempt Failure(string email, IPAddress? ipAddress, string reason, DateTimeOffset now) =>
        new()
        {
            NormalizedEmail = Normalize(email),
            IpAddress = ipAddress,
            Succeeded = false,
            FailureReason = Guard.Required(reason, FailureReasonMaxLength, "login_attempt.reason_invalid"),
            AttemptedAt = now
        };

    // The email comes straight from the login form (attacker-controlled): normalise and cut it, never reject it.
    private static string Normalize(string? email)
    {
        var cut = Guard.Truncate(email?.Trim(), NormalizedEmailMaxLength) ?? string.Empty;
        return cut.ToUpperInvariant();
    }
}
