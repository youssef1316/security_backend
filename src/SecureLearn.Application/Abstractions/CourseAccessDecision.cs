namespace SecureLearn.Application.Abstractions;

/// <summary>
/// The three possible answers of a course-scope check. The split between <see cref="NotLinked"/> and
/// <see cref="Forbidden"/> exists so the API can answer 404 (do not reveal that the offering exists) or 403.
/// </summary>
public enum CourseAccessDecision
{
    /// <summary>The user holds a role on this offering that may do the action.</summary>
    Allowed,

    /// <summary>
    /// The user has no valid link to this offering (or the offering does not exist, or the account is inactive).
    /// Answer 404, exactly like a missing offering.
    /// </summary>
    NotLinked,

    /// <summary>The user is linked to the offering but none of their roles on it may do this action. Answer 403.</summary>
    Forbidden
}
