namespace SecureLearn.Application.Features.Staff;

/// <summary>A TA or Lecturer on one offering. No email, no account state.</summary>
public sealed record StaffMemberDto(
    Guid UserId,
    string FullName,
    string? UniversityId,
    string Role,
    DateTimeOffset ValidFrom,
    DateTimeOffset? ValidUntil);
