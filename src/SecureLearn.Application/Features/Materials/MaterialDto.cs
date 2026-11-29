namespace SecureLearn.Application.Features.Materials;

/// <summary>
/// A course material as the client sees it. Never contains the storage key or any path. <c>WeekNumber</c> is the weekly
/// segment (1..12), null = "General". <c>IsHidden</c> is true when staff hid it from students (students never receive a hidden one).
/// </summary>
public sealed record MaterialDto(
    Guid Id,
    Guid OfferingId,
    string Title,
    string ContentType,
    long SizeBytes,
    string Sha256,
    DateTimeOffset? VisibleFrom,
    DateTimeOffset CreatedAt,
    int? WeekNumber,
    bool IsHidden);
