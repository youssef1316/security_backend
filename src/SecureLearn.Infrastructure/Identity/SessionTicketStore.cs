using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Identity;

/// <summary>
/// Keeps the login session on the server (table <c>user_sessions</c>) instead of inside the cookie. The cookie only
/// holds a random key; the database holds the SHA-256 hash of that key plus the encrypted ticket (design D26).
/// Consequences: logout and "revoke session" work immediately, and a stolen database dump contains no usable keys.
/// A singleton (the cookie handler keeps one for the app's lifetime), so every call opens its own short-lived scope.
/// </summary>
internal sealed class SessionTicketStore(
    IServiceScopeFactory scopeFactory,
    IDataProtectionProvider dataProtection,
    IClock clock,
    IHttpContextAccessor httpContextAccessor,
    ILogger<SessionTicketStore> logger) : ITicketStore
{
    /// <summary>Hard limit from login, no matter how often the 30-minute sliding window is renewed.</summary>
    public static readonly TimeSpan AbsoluteLifetime = TimeSpan.FromHours(8);

    /// <summary>"Last seen" is written at most this often per session (cuts database writes).</summary>
    public static readonly TimeSpan LastSeenThrottle = TimeSpan.FromMinutes(1);

    private readonly IDataProtector _protector = dataProtection.CreateProtector("SecureLearn.SessionTicket.v1");

    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        var userIdText = ticket.Principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdText, out var userId))
        {
            throw new InvalidOperationException("The ticket has no valid user id.");
        }

        var key = SessionKey.NewSecret();
        var now = clock.UtcNow;
        var http = httpContextAccessor.HttpContext;
        var session = UserSession.Start(
            userId,
            SessionKey.Hash(key),
            http?.Connection.RemoteIpAddress,
            http?.Request.Headers.UserAgent.ToString(),
            now,
            now + AbsoluteLifetime);

        EnsureSessionClaim(ticket, session.Id);
        session.SetTicket(Protect(ticket));

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.UserSessions.Add(session);
        await db.SaveChangesAsync();
        return key;
    }

    public async Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var session = await FindAsync(db, key);
        if (session is null || !session.IsActiveAt(clock.UtcNow))
        {
            return; // revoked or expired meanwhile: a renewal must not bring it back
        }

        // The ticket may have been rebuilt from the user's claims (stamp check, password change) and lost the claim.
        EnsureSessionClaim(ticket, session.Id);
        session.SetTicket(Protect(ticket));
        await db.SaveChangesAsync();
    }

    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var session = await FindAsync(db, key);
        var now = clock.UtcNow;

        // Unknown key, revoked, past the 8 hour limit, or a half-created row: no session.
        if (session is null || !session.IsActiveAt(now) || session.TicketData is null)
        {
            return null;
        }

        var ticket = Unprotect(session.TicketData);
        if (ticket is null)
        {
            return null;
        }

        if (now - session.LastSeenAt >= LastSeenThrottle)
        {
            session.Touch(now);
            await db.SaveChangesAsync();
        }

        return ticket;
    }

    public async Task RemoveAsync(string key)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var session = await FindAsync(db, key);
        if (session is null)
        {
            return;
        }

        session.Revoke(clock.UtcNow); // keeps the row (audit trail); a second revoke changes nothing
        await db.SaveChangesAsync();
    }

    private static Task<UserSession?> FindAsync(AppDbContext db, string key)
    {
        // Only the hash is compared, so the key itself never reaches the database or the logs.
        var hash = SessionKey.Hash(key);
        return db.UserSessions.FirstOrDefaultAsync(s => s.TicketKeyHash == hash);
    }

    private static void EnsureSessionClaim(AuthenticationTicket ticket, Guid sessionId)
    {
        var identity = ticket.Principal.Identities.First();
        foreach (var old in identity.FindAll(SessionClaims.SessionId).ToList())
        {
            identity.RemoveClaim(old);
        }

        identity.AddClaim(new Claim(SessionClaims.SessionId, sessionId.ToString()));
    }

    private byte[] Protect(AuthenticationTicket ticket) => _protector.Protect(TicketSerializer.Default.Serialize(ticket));

    private AuthenticationTicket? Unprotect(byte[] data)
    {
        try
        {
            return TicketSerializer.Default.Deserialize(_protector.Unprotect(data));
        }
        catch (System.Security.Cryptography.CryptographicException ex)
        {
            // Keys were lost or rotated away: treat as "not logged in" (never log the data itself).
            logger.LogWarning(ex, "A session ticket could not be decrypted; treating the session as invalid.");
            return null;
        }
    }
}
