namespace SecureLearn.Application.Abstractions;

/// <summary>
/// A file that was streamed into the storage's private staging area but is not yet stored under a key. <see cref="Token"/>
/// is opaque and made by the storage. <see cref="Header"/> holds the first bytes (for the magic-byte check).
/// </summary>
public sealed record StagedFile(string Token, long SizeBytes, string Sha256, ReadOnlyMemory<byte> Header);
