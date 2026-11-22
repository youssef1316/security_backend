namespace SecureLearn.Application.Abstractions;

/// <summary>The only source of "now" in the app, so tests can freeze time. Always UTC.</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
