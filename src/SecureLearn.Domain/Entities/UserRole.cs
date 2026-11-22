using Microsoft.AspNetCore.Identity;
using SecureLearn.Domain.Enums;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Entities;

/// <summary>
/// A role granted to a user (table <c>user_roles</c>), either globally or for one course offering.
/// The primary key is (user_id, role_id, scope_id); global rows use <see cref="GlobalScopeId"/> (Guid.Empty)
/// so the key column is never null (refinement D4: a user can be TA on several offerings).
/// </summary>
public sealed class UserRole : IdentityUserRole<Guid>
{
    /// <summary>The non-null "no offering" marker stored in <c>scope_id</c> for global roles.</summary>
    public static readonly Guid GlobalScopeId = Guid.Empty;

    public ScopeType ScopeType { get; private set; } = ScopeType.Global;
    public Guid ScopeId { get; private set; } = GlobalScopeId;
    public DateTimeOffset ValidFrom { get; private set; }
    public DateTimeOffset? ValidUntil { get; private set; }

    /// <summary>Null only for the bootstrap System Admin, who has no assigner.</summary>
    public Guid? AssignedBy { get; private set; }

    // Public (not private) only because Identity's UserStore needs a parameterless constructor to create rows.
    // Application code must use the factories below.
    public UserRole()
    {
    }

    public static UserRole Global(Guid userId, Guid roleId, Guid? assignedBy, DateTimeOffset validFrom) =>
        Build(userId, roleId, ScopeType.Global, GlobalScopeId, assignedBy, validFrom, null);

    public static UserRole ForOffering(Guid userId, Guid roleId, Guid offeringId, Guid? assignedBy,
        DateTimeOffset validFrom, DateTimeOffset? validUntil)
    {
        if (offeringId == Guid.Empty)
        {
            throw new DomainException("user_role.scope_invalid");
        }

        return Build(userId, roleId, ScopeType.Course, offeringId, assignedBy, validFrom, validUntil);
    }

    /// <summary>True when <paramref name="now"/> lies inside [ValidFrom, ValidUntil).</summary>
    public bool IsValidAt(DateTimeOffset now) => now >= ValidFrom && (ValidUntil is null || now < ValidUntil);

    /// <summary>Ends the role now (staff revoke = <c>valid_until = now</c>). A role that already ended is left alone.</summary>
    public void Revoke(DateTimeOffset now)
    {
        if (ValidUntil is not null && ValidUntil <= now)
        {
            return;
        }

        // The DB requires valid_until > valid_from, so a revoke in the same instant as the grant moves 1 microsecond forward.
        ValidUntil = now > ValidFrom ? now : ValidFrom.AddMicroseconds(1);
    }

    /// <summary>
    /// Gives a role that was revoked back again. The key is (user, role, scope), so the old row is reused instead of a
    /// second row: the window restarts now and the assigner is replaced (the audit log keeps the history).
    /// A role that is valid right now cannot be reinstated.
    /// </summary>
    public void Reinstate(Guid? assignedBy, DateTimeOffset now) => Reinstate(assignedBy, now, null);

    /// <summary>Same as <see cref="Reinstate(Guid?, DateTimeOffset)"/> but the new window ends at <paramref name="validUntil"/> (null = open-ended).</summary>
    public void Reinstate(Guid? assignedBy, DateTimeOffset now, DateTimeOffset? validUntil)
    {
        if (IsValidAt(now))
        {
            throw new DomainException("user_role.already_active");
        }

        if (assignedBy == Guid.Empty)
        {
            throw new DomainException("user_role.ids_invalid");
        }

        if (validUntil is not null && validUntil <= now)
        {
            throw new DomainException("user_role.invalid_period");
        }

        ValidFrom = now;
        ValidUntil = validUntil;
        AssignedBy = assignedBy;
    }

    private static UserRole Build(Guid userId, Guid roleId, ScopeType scopeType, Guid scopeId, Guid? assignedBy,
        DateTimeOffset validFrom, DateTimeOffset? validUntil)
    {
        if (userId == Guid.Empty || roleId == Guid.Empty)
        {
            throw new DomainException("user_role.ids_invalid");
        }

        if (validUntil is not null && validUntil <= validFrom)
        {
            throw new DomainException("user_role.invalid_period");
        }

        if (assignedBy == Guid.Empty)
        {
            throw new DomainException("user_role.ids_invalid");
        }

        return new UserRole
        {
            UserId = userId,
            RoleId = roleId,
            ScopeType = scopeType,
            ScopeId = scopeId,
            ValidFrom = validFrom,
            ValidUntil = validUntil,
            AssignedBy = assignedBy
        };
    }
}
