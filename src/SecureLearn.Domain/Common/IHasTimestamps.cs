namespace SecureLearn.Domain.Common;

/// <summary>Entities whose CreatedAt/UpdatedAt are stamped automatically by the TimestampInterceptor.</summary>
public interface IHasTimestamps
{
    DateTimeOffset CreatedAt { get; }
    DateTimeOffset UpdatedAt { get; }
}
