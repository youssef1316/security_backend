namespace SecureLearn.Application.Abstractions;

/// <summary>
/// One event for <c>audit_logs</c>. <see cref="UserId"/> is the acting user; leave it null to use the signed-in user
/// (events before sign-in, such as a failed login, pass the user explicitly or null).
/// Set <see cref="BySystem"/> for something the application did on its own (for example the automatic completion of an
/// enrolment): the row then has NO user, even when the work was triggered from a request.
/// <see cref="OldValues"/> / <see cref="NewValues"/> map field name to value: pass the FULL before/after state of the
/// fields you know about and the logger keeps only the fields that changed. Secrets (password, token, hash, secret,
/// stamp, ticket, cookie) are removed by the logger as a safety net, but callers must not pass them in the first place.
/// </summary>
public sealed record AuditEntry(
    string Action,
    Guid? UserId,
    string? EntityType = null,
    string? EntityId = null,
    IReadOnlyDictionary<string, object?>? NewValues = null,
    IReadOnlyDictionary<string, object?>? OldValues = null,
    bool BySystem = false);

/// <summary>
/// Writes rows to the append-only <c>audit_logs</c> table. IP address, correlation id and (when not given) the user are
/// filled in automatically.
/// </summary>
public interface IAuditLogger
{
    /// <summary>
    /// Queues the row on the current unit of work. It is saved by the SAME <c>SaveChanges</c> (one transaction) as the
    /// business change: if that save fails, no audit row is written. Use for every action that changes data.
    /// </summary>
    void Add(AuditEntry entry);

    /// <summary>
    /// Writes the row immediately with its own save, independent of any pending business change. Use for events that
    /// have no business transaction (failed login, access denied).
    /// </summary>
    Task WriteNowAsync(AuditEntry entry, CancellationToken cancellationToken);
}
