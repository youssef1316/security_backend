using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Auditing;

/// <summary>
/// The one writer of <c>audit_logs</c>.
/// <para><b>Add</b> puts the row on the request's own <see cref="AppDbContext"/>, so it commits (or rolls back) with the
/// business change in a single <c>SaveChanges</c> transaction.</para>
/// <para><b>WriteNowAsync</b> uses a brand-new DbContext from a short-lived scope. That matters: the request's context may
/// hold half-finished business changes, and a normal save there would write them too. A separate context writes only the
/// audit row, and a rolled-back business change cannot take the denial or failed-login record with it.</para>
/// </summary>
internal sealed class AuditLogger(
    AppDbContext db,
    IServiceScopeFactory scopes,
    ICurrentUser currentUser,
    IClientContext client,
    IClock clock) : IAuditLogger
{
    public void Add(AuditEntry entry) => db.AuditLogs.Add(Build(entry));

    public async Task WriteNowAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        var row = Build(entry);

        await using var scope = scopes.CreateAsyncScope();
        var ownContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        ownContext.AuditLogs.Add(row);
        await ownContext.SaveChangesAsync(cancellationToken);
    }

    private AuditLog Build(AuditEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var (oldJson, newJson) = AuditValues.Build(entry.OldValues, entry.NewValues);
        return AuditLog.Record(
            entry.Action, clock.UtcNow, entry.BySystem ? null : entry.UserId ?? currentUser.UserId, entry.EntityType, entry.EntityId,
            oldJson, newJson, client.IpAddress, client.CorrelationId);
    }
}
