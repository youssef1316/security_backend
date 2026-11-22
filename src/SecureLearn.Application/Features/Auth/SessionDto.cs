namespace SecureLearn.Application.Features.Auth;

/// <summary>One active session of the signed-in user. Never contains the cookie key or its hash.</summary>
public sealed record SessionDto(
    Guid Id,
    string? IpAddress,
    string? UserAgent,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset ExpiresAt,
    bool IsCurrent);
