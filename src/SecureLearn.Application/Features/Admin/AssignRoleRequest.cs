namespace SecureLearn.Application.Features.Admin;

/// <summary>
/// Body of <c>POST /api/admin/users/{id}/roles</c>: only CourseDirector, Lecturer, StudentsAdmin or SystemAdmin are accepted.
/// <see cref="DepartmentId"/> is REQUIRED for CourseDirector (the director takes over that department's active offerings,
/// D103) and must be left out for every other role.
/// </summary>
public sealed record AssignRoleRequest(string? Role, Guid? DepartmentId = null);
