using System.Net;
using SecureLearn.Domain.Common;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Entities;

/// <summary>
/// Server-side record of one login session (table <c>user_sessions</c>). Only the SHA-256 hash of the cookie key is stored,
/// never the key itself.
/// </summary>
public sealed class UserSession
{
    public const int UserAgentMaxLength = 512;

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string TicketKeyHash { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset LastSeenAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }
    public IPAddress? IpAddress { get; private set; }
    public string? UserAgent { get; private set; }

    /// <summary>
    /// The authentication ticket, already encrypted with Data Protection (column <c>ticket_data</c>, refinement D26).
    /// Null only for a row that has not been completed yet; such a row can never be used to sign in.
    /// </summary>
    public byte[]? TicketData { get; private set; }

    private UserSession()
    {
    }

    public static UserSession Start(Guid userId, string ticketKeyHash, IPAddress? ipAddress, string? userAgent,
        DateTimeOffset now, DateTimeOffset expiresAt)
    {
        if (expiresAt <= now)
        {
            throw new DomainException("session.invalid_expiry");
        }

        return new UserSession
        {
            Id = Guid.CreateVersion7(),
            UserId = Guard.NotEmpty(userId, "session.user_invalid"),
            TicketKeyHash = Guard.Sha256Hex(ticketKeyHash, "session.key_hash_invalid"),
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = expiresAt,
            IpAddress = ipAddress,
            // An over-long User-Agent is attacker-controlled input: cut it instead of failing the login.
            UserAgent = Guard.Truncate(userAgent, UserAgentMaxLength)
        };
    }

    public bool IsActiveAt(DateTimeOffset now) => RevokedAt is null && now < ExpiresAt;

    /// <summary>Records activity. Never moves backwards.</summary>
    public void Touch(DateTimeOffset now)
    {
        if (now > LastSeenAt)
        {
            LastSeenAt = now;
        }
    }

    /// <summary>Stores (or replaces) the protected ticket bytes.</summary>
    public void SetTicket(byte[] protectedTicket)
    {
        ArgumentNullException.ThrowIfNull(protectedTicket);
        if (protectedTicket.Length == 0)
        {
            throw new DomainException("session.ticket_invalid");
        }

        TicketData = protectedTicket;
    }

    /// <summary>Ends the session. Revoking twice keeps the first timestamp.</summary>
    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}
