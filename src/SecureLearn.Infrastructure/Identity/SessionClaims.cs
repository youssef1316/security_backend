namespace SecureLearn.Infrastructure.Identity;

internal static class SessionClaims
{
    /// <summary>
    /// Claim carrying the <c>user_sessions.id</c> of the session. It lives inside the encrypted ticket, so a client
    /// cannot forge it. Lets the app say "this is the current session" and revoke the others.
    /// </summary>
    public const string SessionId = "lms:sid";

    /// <summary>
    /// Present (value "true") only while the account's password is temporary (D62). Issued when the principal is built
    /// (login, password-change re-issue, 1-minute stamp re-check), so it always reflects the database within a minute,
    /// and it lives inside the encrypted ticket so a client cannot remove it.
    /// </summary>
    public const string MustChangePassword = "lms:must_change_password";
}
