namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Outcome of checking a password for a sign-in. <see cref="LockedOut"/> also covers "this wrong guess just locked the account".
/// <see cref="TemporaryPasswordExpired"/> = the password is right but it is a temporary one whose login window has passed
/// (D61); the caller treats it as a failure and the user sees the same generic error.
/// </summary>
public enum PasswordCheck
{
    Succeeded,
    Failed,
    LockedOut,
    TemporaryPasswordExpired
}
