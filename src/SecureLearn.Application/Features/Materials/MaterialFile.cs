namespace SecureLearn.Application.Features.Materials;

/// <summary>What a download needs from the database (kept inside the server: it holds the storage key).</summary>
public sealed record MaterialFile(string StorageKey, string Title, string ContentType, long SizeBytes);
