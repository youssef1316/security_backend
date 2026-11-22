using System.Net;

namespace SecureLearn.Application.Abstractions;

/// <summary>Facts about the caller's connection (never trusted for decisions, only recorded).</summary>
public interface IClientContext
{
    /// <summary>The client address after forwarded headers were applied (null when unknown, e.g. in-memory tests).</summary>
    IPAddress? IpAddress { get; }

    string? UserAgent { get; }

    string? CorrelationId { get; }
}
