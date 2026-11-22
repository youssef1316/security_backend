namespace SecureLearn.Application.Features.Admin;

/// <summary>
/// Client-settable fields of a new account. <c>Role</c> is the optional global marker (Student, TA or Lecturer);
/// nothing else (id, password, active flag) can be sent.
/// </summary>
public sealed record CreateUserRequest(string? Email, string? FullName, string? UniversityId, Guid? DepartmentId, string? Role);
