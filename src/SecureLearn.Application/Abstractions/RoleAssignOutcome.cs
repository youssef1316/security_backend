namespace SecureLearn.Application.Abstractions;

public enum RoleAssignOutcome
{
    /// <summary>A new global role row was added, or a revoked one was reinstated.</summary>
    Assigned,

    /// <summary>The user already holds the role right now.</summary>
    AlreadyHeld,

    /// <summary>The role does not exist in the roles table (not seeded).</summary>
    RoleMissing,
}
