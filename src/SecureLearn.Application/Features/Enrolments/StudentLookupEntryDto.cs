namespace SecureLearn.Application.Features.Enrolments;

/// <summary>The minimal lookup row for picking a student to enrol: id, name, university id. Never email or account state.</summary>
public sealed record StudentLookupEntryDto(Guid Id, string FullName, string? UniversityId);
