using SecureLearn.Application.Abstractions;

namespace SecureLearn.Web.IntegrationTests.Infrastructure;

/// <summary>A clock tests can move forward, to check expiry rules without waiting.</summary>
public sealed class FakeClock : IClock
{
    private DateTimeOffset _now = DateTimeOffset.UtcNow;

    public DateTimeOffset UtcNow => _now;

    public void Advance(TimeSpan by) => _now += by;
}
