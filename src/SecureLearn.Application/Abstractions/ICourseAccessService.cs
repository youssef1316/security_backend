namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Decides whether a user may do an action inside one course offering. Always answers from the database (role claims
/// in the cookie can be stale and only act as a coarse first gate).
/// </summary>
public interface ICourseAccessService
{
    /// <summary>
    /// Checks <paramref name="userId"/> against <paramref name="offeringId"/>. Allowed, not linked (404) or linked but
    /// not allowed (403). A thrown exception must be treated as "deny" by the caller.
    /// </summary>
    Task<CourseAccessDecision> CheckAsync(Guid userId, Guid offeringId, CourseAction action, CancellationToken cancellationToken);
}
