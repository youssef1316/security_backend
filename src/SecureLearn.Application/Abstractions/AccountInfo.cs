namespace SecureLearn.Application.Abstractions;

/// <summary>
/// The few account facts the auth services need. Never carries the password hash or security stamp.
/// <see cref="MustChangePassword"/> = the password is a temporary one and has to be changed before anything else.
/// <see cref="DepartmentId"/> / <see cref="DepartmentName"/> are the profile department (filled by <c>FindByIdAsync</c> only; the name is
/// null when there is no department or it was deleted).
/// </summary>
public sealed record AccountInfo(
    Guid Id,
    string Email,
    string FullName,
    bool IsActive,
    bool MustChangePassword = false,
    Guid? DepartmentId = null,
    string? DepartmentName = null);
