namespace SecureLearn.Application.Features.Staff;

/// <summary>The minimal lookup row for picking someone to staff an offering: id, name, university id. Never email or account state.</summary>
public sealed record StaffDirectoryEntryDto(Guid Id, string FullName, string? UniversityId);
