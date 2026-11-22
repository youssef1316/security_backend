using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Identity;

/// <summary>Cookie sign-in/out plus the <c>user_sessions</c> queries (implements <see cref="ISessionGateway"/>).</summary>
internal sealed class SessionGateway(
    UserManager<User> users,
    SignInManager<User> signInManager,
    IUserClaimsPrincipalFactory<User> claimsFactory,
    IHttpContextAccessor httpContextAccessor,
    IOptionsMonitor<CookieAuthenticationOptions> cookieOptions,
    SessionTicketStore ticketStore,
    AppDbContext db,
    IClock clock) : ISessionGateway
{
    // Claim name the cookie handler uses inside the cookie to carry the ticket-store key.
    private const string CookieSessionIdClaim = "Microsoft.AspNetCore.Authentication.Cookies-SessionId";

    private HttpContext Http => httpContextAccessor.HttpContext
        ?? throw new InvalidOperationException("Session operations need an HTTP request.");

    public async Task EndPresentedSessionAsync(CancellationToken cancellationToken)
    {
        var options = cookieOptions.Get(IdentityConstants.ApplicationScheme);
        var name = options.Cookie.Name!;
        var raw = options.CookieManager.GetRequestCookie(Http, name);
        if (string.IsNullOrEmpty(raw))
        {
            return;
        }

        // Revoke the row the cookie points to (if the cookie is genuine), then make the request look cookie-less.
        var key = options.TicketDataFormat.Unprotect(raw)?.Principal.FindFirst(CookieSessionIdClaim)?.Value;
        if (!string.IsNullOrEmpty(key))
        {
            await ticketStore.RemoveAsync(key);
        }

        var remaining = Http.Request.Cookies
            .Where(c => !c.Key.StartsWith(name, StringComparison.Ordinal))
            .Select(c => $"{c.Key}={c.Value}");
        Http.Request.Headers.Cookie = new StringValues(string.Join("; ", remaining));
    }

    public async Task SignInAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString())
            ?? throw new InvalidOperationException("Cannot sign in an unknown user.");

        var principal = await claimsFactory.CreateAsync(user);
        await Http.SignInAsync(IdentityConstants.ApplicationScheme, principal, new AuthenticationProperties { IsPersistent = false });

        // From here the request acts as this user (the antiforgery token for the response is bound to it).
        Http.User = principal;
    }

    public async Task RefreshSignInAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is not null)
        {
            await signInManager.RefreshSignInAsync(user);
        }
    }

    public async Task SignOutAsync(CancellationToken cancellationToken)
    {
        // The cookie handler calls SessionTicketStore.RemoveAsync, which sets revoked_at.
        await Http.SignOutAsync(IdentityConstants.ApplicationScheme);
        Http.User = new ClaimsPrincipal(new ClaimsIdentity());
    }

    public async Task<IReadOnlyList<SessionDto>> ListActiveAsync(
        Guid userId, Guid? currentSessionId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var rows = await db.UserSessions.AsNoTracking()
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now)
            .OrderByDescending(s => s.LastSeenAt)
            .Select(s => new { s.Id, s.IpAddress, s.UserAgent, s.CreatedAt, s.LastSeenAt, s.ExpiresAt })
            .ToListAsync(cancellationToken);

        return rows
            .Select(s => new SessionDto(
                s.Id, s.IpAddress?.ToString(), s.UserAgent, s.CreatedAt, s.LastSeenAt, s.ExpiresAt, s.Id == currentSessionId))
            .ToList();
    }

    public async Task<bool> RevokeAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var changed = await db.UserSessions
            .Where(s => s.Id == sessionId && s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), cancellationToken);
        return changed > 0;
    }

    public Task<int> RevokeAllExceptAsync(Guid userId, Guid? exceptSessionId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        return db.UserSessions
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now
                        && (exceptSessionId == null || s.Id != exceptSessionId))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, now), cancellationToken);
    }
}
