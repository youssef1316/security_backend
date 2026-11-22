using SecureLearn.Application.Abstractions;

namespace SecureLearn.Infrastructure.Time;

internal sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
