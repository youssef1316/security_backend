namespace SecureLearn.Application.Features.Announcements;

/// <summary><c>OfferingId</c> is null for a global (system-wide) announcement.</summary>
public sealed record AnnouncementDto(
    Guid Id,
    Guid? OfferingId,
    string Title,
    string Body,
    string? AuthorName,
    DateTimeOffset PublishedAt);
