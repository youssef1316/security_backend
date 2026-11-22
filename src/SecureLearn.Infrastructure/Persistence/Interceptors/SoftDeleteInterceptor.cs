using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Common;

namespace SecureLearn.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Turns a "remove this row" request into "set DeletedAt" for soft-deletable entities, so nothing in those tables is
/// physically deleted by the app. Must be registered BEFORE the TimestampInterceptor so UpdatedAt is stamped too.
/// </summary>
internal sealed class SoftDeleteInterceptor(IClock clock) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Convert(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Convert(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Convert(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var now = clock.UtcNow;
        var converted = false;
        foreach (var entry in context.ChangeTracker.Entries<ISoftDeletable>())
        {
            if (entry.State != EntityState.Deleted)
            {
                continue;
            }

            // Back to Unchanged first, so only the columns we touch below are written.
            entry.State = EntityState.Unchanged;
            entry.Entity.MarkDeleted(now);
            entry.Property(nameof(ISoftDeletable.DeletedAt)).IsModified = true;
            converted = true;
        }

        if (converted)
        {
            // MarkDeleted can change other fields too (e.g. User.IsActive); let EF notice them.
            context.ChangeTracker.DetectChanges();
        }
    }
}
