namespace SecureLearn.Application.Features.Auth;

/// <summary>Rules for temporary passwords (design D61). One value for every way a temporary password is issued.</summary>
public static class TemporaryPasswordPolicy
{
    /// <summary>
    /// How long a temporary password works for LOGIN: new accounts, the System Admin's reset and the Development
    /// bootstrap admin all use this. After it the user must ask a System Admin for a new one.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(72);
}
