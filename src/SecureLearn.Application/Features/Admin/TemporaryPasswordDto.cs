namespace SecureLearn.Application.Features.Admin;

/// <summary>
/// The answer to "reset password": a new random temporary password for <see cref="UserId"/>, shown ONCE (only its hash
/// is stored). The user's sessions are gone and they must change it at next login. Never log it. <see cref="ToString"/> hides it.
/// </summary>
public sealed record TemporaryPasswordDto(Guid UserId, string TemporaryPassword, DateTimeOffset TemporaryPasswordExpiresAt)
{
    public override string ToString() => $"TemporaryPasswordDto {{ UserId = {UserId}, TemporaryPassword = [REDACTED] }}";
}
