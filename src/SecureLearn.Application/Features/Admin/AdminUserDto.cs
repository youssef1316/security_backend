using SecureLearn.Application.Features.Auth;

namespace SecureLearn.Application.Features.Admin;

/// <summary>
/// One account as the System Admin sees it. No academic data, and never the password hash, security stamp or tokens.
/// <see cref="MustChangePassword"/> = the user still has a temporary password. <see cref="Roles"/> = roles valid right now (global and per offering).
/// </summary>
public sealed record AdminUserDto(
    Guid Id,
    string Email,
    string FullName,
    string? UniversityId,
    Guid? DepartmentId,
    bool IsActive,
    bool MustChangePassword,
    bool IsLockedOut,
    DateTimeOffset CreatedAt,
    IReadOnlyList<RoleAssignmentDto> Roles);
