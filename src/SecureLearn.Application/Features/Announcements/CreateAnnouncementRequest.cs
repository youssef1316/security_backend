namespace SecureLearn.Application.Features.Announcements;

/// <summary>Body of an announcement POST. The author and the time are set by the server.</summary>
public sealed record CreateAnnouncementRequest(string? Title, string? Body);
