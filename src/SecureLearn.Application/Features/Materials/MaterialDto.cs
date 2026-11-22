namespace SecureLearn.Application.Features.Materials;

/// <summary>A course material as the client sees it. Never contains the storage key or any path.</summary>
public sealed record MaterialDto(
    Guid Id,
    Guid OfferingId,
    string Title,
    string ContentType,
    long SizeBytes,
    string Sha256,
    DateTimeOffset? VisibleFrom,
    DateTimeOffset CreatedAt);
