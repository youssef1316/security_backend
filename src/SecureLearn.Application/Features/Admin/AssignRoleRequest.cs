namespace SecureLearn.Application.Features.Admin;

/// <summary>Body of <c>POST /api/admin/users/{id}/roles</c>: only CourseDirector, StudentsAdmin or SystemAdmin are accepted.</summary>
public sealed record AssignRoleRequest(string? Role);
