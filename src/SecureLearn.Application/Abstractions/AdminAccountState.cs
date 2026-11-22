namespace SecureLearn.Application.Abstractions;

/// <summary>The editable facts of an account, as stored now. Never carries the password hash or security stamp.</summary>
public sealed record AdminAccountState(Guid Id, string Email, string FullName, string? UniversityId, Guid? DepartmentId, bool IsActive);
