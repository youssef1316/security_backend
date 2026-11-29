namespace SecureLearn.Application.Features.Auth;

/// <summary>
/// The signed-in user. <see cref="MustChangePassword"/> = the password is temporary: until it is changed only
/// <c>GET /api/me</c>, <c>POST /api/me/password</c>, <c>POST /api/auth/logout</c> and <c>GET /api/auth/csrf</c> work (D62).
/// <see cref="DepartmentId"/> / <see cref="DepartmentName"/> = the profile department (null when none): a Course Director's new
/// courses take it, and the client shows it read-only.
/// </summary>
public sealed record MeDto(
    Guid Id,
    string Email,
    string FullName,
    IReadOnlyList<RoleAssignmentDto> Roles,
    bool MustChangePassword = false,
    Guid? DepartmentId = null,
    string? DepartmentName = null);
