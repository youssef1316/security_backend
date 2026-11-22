namespace SecureLearn.Application.Features.Auth;

/// <summary>
/// The signed-in user. <see cref="MustChangePassword"/> = the password is temporary: until it is changed only
/// <c>GET /api/me</c>, <c>POST /api/me/password</c>, <c>POST /api/auth/logout</c> and <c>GET /api/auth/csrf</c> work (D62).
/// </summary>
public sealed record MeDto(Guid Id, string Email, string FullName, IReadOnlyList<RoleAssignmentDto> Roles, bool MustChangePassword = false);
