namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Outcome of <see cref="IFileStorage.StageAsync"/>. <see cref="File"/> is null when the stream carried MORE than the
/// allowed number of bytes (the partial data is already removed); <see cref="BytesRead"/> is what was counted.
/// </summary>
public sealed record StageResult(StagedFile? File, long BytesRead);
