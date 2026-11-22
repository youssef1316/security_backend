using System.Net;
using SecureLearn.Domain.Common;

namespace SecureLearn.Domain.Entities;

/// <summary>
/// One security-relevant event (table <c>audit_logs</c>). Append-only: there is no method that changes a row, and the
/// database role used by the app has no UPDATE or DELETE on this table.
/// </summary>
public sealed class AuditLog
{
    public const int ActionMaxLength = 64;
    public const int EntityTypeMaxLength = 64;
    public const int EntityIdMaxLength = 64;
    public const int CorrelationIdMaxLength = 64;

    public long Id { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>The acting user. Set to null by the database if that user row is ever removed.</summary>
    public Guid? UserId { get; private set; }

    public string Action { get; private set; } = string.Empty;
    public string? EntityType { get; private set; }
    public string? EntityId { get; private set; }

    /// <summary>JSON text (jsonb column), changed fields only, already redacted by the caller.</summary>
    public string? OldValues { get; private set; }

    public string? NewValues { get; private set; }
    public IPAddress? IpAddress { get; private set; }
    public string? CorrelationId { get; private set; }

    private AuditLog()
    {
    }

    public static AuditLog Record(string action, DateTimeOffset occurredAt, Guid? userId, string? entityType,
        string? entityId, string? oldValues, string? newValues, IPAddress? ipAddress, string? correlationId) =>
        new()
        {
            Action = Guard.Required(action, ActionMaxLength, "audit.action_invalid"),
            OccurredAt = occurredAt,
            UserId = userId,
            EntityType = Guard.Optional(entityType, EntityTypeMaxLength, "audit.entity_type_invalid"),
            EntityId = Guard.Optional(entityId, EntityIdMaxLength, "audit.entity_id_invalid"),
            OldValues = oldValues,
            NewValues = newValues,
            IpAddress = ipAddress,
            // The correlation id can come from a request header, so cut it rather than fail.
            CorrelationId = Guard.Truncate(correlationId, CorrelationIdMaxLength)
        };
}
