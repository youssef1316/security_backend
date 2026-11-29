using Microsoft.AspNetCore.Identity;
using SecureLearn.Domain.Common;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Entities;

/// <summary>
/// An application user (table <c>users</c>). Derives from <see cref="IdentityUser{TKey}"/> so ASP.NET Core Identity can
/// manage passwords and lockout; this is the one accepted Domain exception (see BACKEND_RULES.md section 2).
/// Accounts made by an admin get a random temporary password and must change it at first login (<see cref="MustChangePassword"/>).
/// </summary>
public sealed class User : IdentityUser<Guid>, IHasTimestamps, ISoftDeletable
{
    public const int FullNameMaxLength = 200;
    public const int UniversityIdMaxLength = 20;
    public const int EmailMaxLength = 256;

    public string FullName { get; private set; } = string.Empty;
    public string? UniversityId { get; private set; }
    public Guid? DepartmentId { get; private set; }
    public bool IsActive { get; private set; }

    /// <summary>True while the password is a temporary one (admin-created account, admin reset, bootstrap admin). The user may only change it.</summary>
    public bool MustChangePassword { get; private set; }

    /// <summary>When the temporary password stops working for LOGIN. Null when <see cref="MustChangePassword"/> is false.</summary>
    public DateTimeOffset? TempPasswordExpiresAt { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    private User()
    {
    }

    /// <summary>Creates an active account with no password. Timestamps are stamped by the TimestampInterceptor on save.</summary>
    public static User Create(string email, string fullName, string? universityId, Guid? departmentId)
    {
        var cleanEmail = Guard.Required(email, EmailMaxLength, "user.email_invalid");
        var at = cleanEmail.IndexOf('@', StringComparison.Ordinal);
        if (at < 1 || at == cleanEmail.Length - 1)
        {
            throw new DomainException("user.email_invalid");
        }

        return new User
        {
            Id = Guid.CreateVersion7(),
            UserName = cleanEmail,
            Email = cleanEmail,
            FullName = Guard.Required(fullName, FullNameMaxLength, "user.full_name_invalid"),
            UniversityId = Guard.Optional(universityId, UniversityIdMaxLength, "user.university_id_invalid"),
            DepartmentId = departmentId is null ? null : Guard.NotEmpty(departmentId.Value, "user.department_invalid"),
            IsActive = true
        };
    }

    public void UpdateProfile(string fullName, string? universityId, Guid? departmentId)
    {
        FullName = Guard.Required(fullName, FullNameMaxLength, "user.full_name_invalid");
        UniversityId = Guard.Optional(universityId, UniversityIdMaxLength, "user.university_id_invalid");
        DepartmentId = departmentId is null ? null : Guard.NotEmpty(departmentId.Value, "user.department_invalid");
    }

    /// <summary>Moves the profile to another department (used when a user becomes Course Director of it, D103). Empty id throws <c>user.department_invalid</c>.</summary>
    public void ChangeDepartment(Guid departmentId) =>
        DepartmentId = Guard.NotEmpty(departmentId, "user.department_invalid");

    /// <summary>Marks the current password as temporary: it must be changed at first login and stops working for login at <paramref name="expiresAt"/>.</summary>
    public void RequireInitialPasswordChange(DateTimeOffset expiresAt)
    {
        MustChangePassword = true;
        TempPasswordExpiresAt = expiresAt;
    }

    /// <summary>Called when the user has chosen their own password.</summary>
    public void ClearTemporaryPassword()
    {
        MustChangePassword = false;
        TempPasswordExpiresAt = null;
    }

    /// <summary>True when the password is temporary and its login window has passed.</summary>
    public bool IsTemporaryPasswordExpiredAt(DateTimeOffset now) =>
        MustChangePassword && TempPasswordExpiresAt is { } expiresAt && now >= expiresAt;

    public void Deactivate() => IsActive = false;

    public void Reactivate()
    {
        if (DeletedAt is not null)
        {
            throw new DomainException("user.deleted");
        }

        IsActive = true;
    }

    public void MarkDeleted(DateTimeOffset now)
    {
        DeletedAt ??= now;
        IsActive = false;
    }
}
