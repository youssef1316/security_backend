using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Common;

namespace SecureLearn.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Runs just before every SaveChanges: new rows get CreatedAt + UpdatedAt, changed rows get a fresh UpdatedAt.
/// The entities have private setters, so we write through the EF change tracker (which can reach them).
/// </summary>
internal sealed class TimestampInterceptor(IClock clock) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Stamp(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Stamp(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Stamp(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var now = clock.UtcNow;
        foreach (var entry in context.ChangeTracker.Entries<IHasTimestamps>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Property(nameof(IHasTimestamps.CreatedAt)).CurrentValue = now;
                    entry.Property(nameof(IHasTimestamps.UpdatedAt)).CurrentValue = now;
                    break;
                case EntityState.Modified:
                    entry.Property(nameof(IHasTimestamps.UpdatedAt)).CurrentValue = now;
                    // CreatedAt is written once and must never change afterwards.
                    entry.Property(nameof(IHasTimestamps.CreatedAt)).IsModified = false;
                    break;
                default:
                    break;
            }
        }
    }
}
