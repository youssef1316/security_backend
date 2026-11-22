namespace SecureLearn.Application.Abstractions;

/// <summary>A person a Course Director wants to staff. <see cref="GlobalRoles"/> = the global roles valid right now.</summary>
public sealed record StaffTarget(Guid Id, string FullName, string? UniversityId, bool IsActive, IReadOnlySet<string> GlobalRoles);
