using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using SecureLearn.Application.Abstractions;

namespace SecureLearn.Infrastructure.Persistence;

/// <summary>The request's <see cref="AppDbContext"/> behind <see cref="IUnitOfWork"/>: one save, optional transaction around several commands.</summary>
internal sealed class UnitOfWork(AppDbContext db) : IUnitOfWork
{
    // PostgreSQL error code for "unique_violation".
    private const string UniqueViolation = "23505";

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    public async Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: UniqueViolation })
        {
            // Nothing was stored (the statement failed). The caller answers 409; the open transaction, if any, is not committed.
            return false;
        }
    }

    public async Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
        new Transaction(await db.Database.BeginTransactionAsync(cancellationToken));

    private sealed class Transaction(IDbContextTransaction inner) : IUnitOfWorkTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken) => inner.CommitAsync(cancellationToken);

        // Disposing an EF transaction that was not committed rolls it back.
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
