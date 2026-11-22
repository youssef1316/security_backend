namespace SecureLearn.Application.Abstractions;

/// <summary>
/// A freshly created account plus its RAW temporary password. The password exists only here and in the one response
/// that shows it; only its hash is stored. <see cref="ToString"/> hides it so an accidental log line cannot leak it.
/// </summary>
public sealed record CreatedAccount(Guid UserId, string TemporaryPassword)
{
    public override string ToString() => $"CreatedAccount {{ UserId = {UserId}, TemporaryPassword = [REDACTED] }}";
}
