namespace SecureLearn.Application.Abstractions;

public enum StaffAssignOutcome
{
    /// <summary>A new course-scope row was added, or an ended one was reinstated.</summary>
    Assigned,

    /// <summary>The person already holds this role on this offering right now.</summary>
    AlreadyAssigned,

    /// <summary>The role does not exist in the roles table (not seeded).</summary>
    RoleMissing,
}
