namespace SecureLearn.Application.Abstractions;

/// <summary>A person a Students Admin wants to enrol. <see cref="GlobalRoles"/> = the global roles valid right now.</summary>
public sealed record StudentTarget(Guid Id, string FullName, string? UniversityId, bool IsActive, IReadOnlySet<string> GlobalRoles);
