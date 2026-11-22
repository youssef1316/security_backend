namespace SecureLearn.Application.Abstractions;

/// <summary>
/// The few account facts the auth services need. Never carries the password hash or security stamp.
/// <see cref="MustChangePassword"/> = the password is a temporary one and has to be changed before anything else.
/// </summary>
public sealed record AccountInfo(Guid Id, string Email, string FullName, bool IsActive, bool MustChangePassword = false);
