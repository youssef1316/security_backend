namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Who is making the current request. Services use this instead of touching HTTP types.
/// When nobody is signed in, <see cref="IsAuthenticated"/> is false and <see cref="UserId"/> is null.
/// Role claims are only a coarse hint: course-level access is always re-checked in the database.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    Guid? UserId { get; }

    string? Email { get; }

    IReadOnlyCollection<string> Roles { get; }

    /// <summary>
    /// True while the account still has a temporary password (claim issued at login and re-read from the database at
    /// each 1-minute security-stamp check, D62). Only a few routes may be used in that state.
    /// </summary>
    bool MustChangePassword { get; }

    /// <summary>The id of the <c>user_sessions</c> row behind this request's cookie (null when anonymous).</summary>
    Guid? SessionId { get; }
}
