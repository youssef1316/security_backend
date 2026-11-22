using Microsoft.AspNetCore.Authorization;
using SecureLearn.Application.Abstractions;

namespace SecureLearn.Web.Authorization;

/// <summary>
/// Why <see cref="CourseScopeHandler"/> refused. The result handler reads it to choose 404 (not linked) or 403 and to
/// write the audit row. It carries only ids and an enum, never request data.
/// </summary>
public sealed class CourseAccessFailure(
    IAuthorizationHandler handler,
    CourseAction action,
    Guid? offeringId,
    CourseAccessDecision decision,
    string reason)
    : AuthorizationFailureReason(handler, reason)
{
    public CourseAction Action { get; } = action;

    /// <summary>Null when the route had no usable offering id (a coding mistake: deny).</summary>
    public Guid? OfferingId { get; } = offeringId;

    public CourseAccessDecision Decision { get; } = decision;
}
