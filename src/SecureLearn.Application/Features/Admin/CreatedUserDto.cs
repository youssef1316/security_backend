namespace SecureLearn.Application.Features.Admin;

/// <summary>
/// The answer to "create account" and (with the same shape of secret) to "reset password". <see cref="TemporaryPassword"/>
/// is the random password the new user logs in with; they must change it at first login. It is shown here ONCE: only its
/// hash is stored and it can never be read again. Never log it. <see cref="ToString"/> hides it.
/// </summary>
public sealed record CreatedUserDto(AdminUserDto User, string TemporaryPassword, DateTimeOffset TemporaryPasswordExpiresAt)
{
    public override string ToString() => $"CreatedUserDto {{ User = {User.Id}, TemporaryPassword = [REDACTED] }}";
}
