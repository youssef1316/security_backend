namespace SecureLearn.Application.Features.Submissions;

/// <summary>What a download needs from the database (kept inside the server: it holds the storage key).</summary>
public sealed record SubmissionFile(string StorageKey, string OriginalFilename, string ContentType, long SizeBytes);
