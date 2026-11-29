namespace SecureLearn.Application.Features.Admin;

/// <summary>
/// Client-settable fields of a new account. <c>Role</c> is the optional global role (Student, TA, Lecturer or CourseDirector);
/// nothing else (id, password, active flag) can be sent. <c>DepartmentId</c> is REQUIRED when the role is CourseDirector
/// (the director takes over that department's active offerings, D103) and optional (the profile department) otherwise.
/// </summary>
public sealed record CreateUserRequest(string? Email, string? FullName, string? UniversityId, Guid? DepartmentId, string? Role);
