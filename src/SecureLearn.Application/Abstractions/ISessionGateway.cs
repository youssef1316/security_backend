using SecureLearn.Application.Features.Auth;

namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Port for the cookie session: signing in and out, and the <c>user_sessions</c> rows behind it.
/// Implemented in Infrastructure (cookie handler + <c>SessionTicketStore</c>).
/// </summary>
public interface ISessionGateway
{
    /// <summary>
    /// Before a login: ends any session the request arrived with (revokes its row) and hides its cookie from the rest
    /// of the pipeline, so the login always starts a fresh session (no session fixation). No-op without a cookie.
    /// </summary>
    Task EndPresentedSessionAsync(CancellationToken cancellationToken);

    /// <summary>Starts a brand-new session for the user and sets the session cookie on the response.</summary>
    Task SignInAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Re-issues the current session's ticket (for example after the security stamp changed).</summary>
    Task RefreshSignInAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Ends the current session (revokes its row and clears the cookie).</summary>
    Task SignOutAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<SessionDto>> ListActiveAsync(Guid userId, Guid? currentSessionId, CancellationToken cancellationToken);

    /// <summary>Revokes one of the user's own sessions. False when the id is not an active session of that user.</summary>
    Task<bool> RevokeAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken);

    /// <summary>Revokes all the user's active sessions except <paramref name="exceptSessionId"/> (null = revoke all). Returns the count.</summary>
    Task<int> RevokeAllExceptAsync(Guid userId, Guid? exceptSessionId, CancellationToken cancellationToken);
}
