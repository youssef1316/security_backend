namespace SecureLearn.Application.Abstractions;

/// <summary>
/// The one "save" of a use case: everything queued on the request's database session (business rows and audit rows
/// added with <see cref="IAuditLogger.Add"/>) is written by a single <see cref="SaveChangesAsync"/>, in one transaction.
/// A use case that must also run other database commands (revoke sessions, issue a token) opens a
/// <see cref="BeginTransactionAsync">transaction</see> around all of it, so either everything is stored or nothing.
/// </summary>
public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Like <see cref="SaveChangesAsync"/>, but a unique-constraint violation (two requests creating the same
    /// course code, offering or staff row at the same moment) returns false instead of throwing. Nothing is stored in
    /// that case, and the caller answers 409. Any other database failure still throws.
    /// </summary>
    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Starts a transaction. Disposing it without <see cref="IUnitOfWorkTransaction.CommitAsync"/> rolls everything back.</summary>
    Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken);
}
