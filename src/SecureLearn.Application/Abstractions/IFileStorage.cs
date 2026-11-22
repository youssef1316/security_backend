namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Where uploaded files live. The use case first STAGES the stream (bytes are counted and hashed while they are written,
/// the stream length is never trusted), inspects the staged file, and only then COMMITS it under a server-made key.
/// Keys are never derived from a client filename. The local-disk implementation keeps the option to move to S3 later.
/// </summary>
public interface IFileStorage
{
    /// <summary>
    /// Copies <paramref name="content"/> to a private staging file, counting bytes and computing SHA-256 on the way.
    /// Stops as soon as more than <paramref name="maxBytes"/> bytes were seen (returns a result with no file).
    /// </summary>
    Task<StageResult> StageAsync(Stream content, long maxBytes, CancellationToken cancellationToken);

    /// <summary>Opens a staged file for reading (to inspect its content before it is committed).</summary>
    Task<Stream> OpenStagedAsync(StagedFile staged, CancellationToken cancellationToken);

    /// <summary>Atomically moves a staged file to <paramref name="storageKey"/> (a rename, never a partial file).</summary>
    Task CommitAsync(StagedFile staged, string storageKey, CancellationToken cancellationToken);

    /// <summary>Removes a staged file that was rejected. Never throws.</summary>
    Task DiscardAsync(StagedFile staged);

    /// <summary>Opens a stored file for streaming, or null when it does not exist.</summary>
    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken);

    /// <summary>Removes a stored file (used when the database save failed after the file was committed). Never throws.</summary>
    Task DeleteAsync(string storageKey);
}
