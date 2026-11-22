namespace SecureLearn.Application.Abstractions;

/// <summary>A database transaction opened by <see cref="IUnitOfWork.BeginTransactionAsync"/>. Dispose without commit = rollback.</summary>
public interface IUnitOfWorkTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken cancellationToken);
}
