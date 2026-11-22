namespace SecureLearn.Application.Features.Admin;

/// <summary>
/// Partial update (PATCH): a field left out (null) stays as it is. So a value cannot be cleared here, only replaced.
/// <c>IsActive = false</c> deactivates (and ends every session of the user), <c>true</c> reactivates.
/// </summary>
public sealed record UpdateUserRequest(string? FullName, string? UniversityId, Guid? DepartmentId, bool? IsActive);
