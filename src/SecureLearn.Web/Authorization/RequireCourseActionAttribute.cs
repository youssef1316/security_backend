using Microsoft.AspNetCore.Authorization;
using SecureLearn.Application.Abstractions;

namespace SecureLearn.Web.Authorization;

/// <summary>
/// Put on an action whose route contains <c>{offeringId:guid}</c>:
/// <c>[RequireCourseAction(CourseAction.UploadMaterial)]</c>. Stack it with a role policy
/// (<c>[Authorize(Policy = Policies.CourseStaff)]</c> on the controller) as the coarse first gate.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class RequireCourseActionAttribute(CourseAction action) : AuthorizeAttribute(Policies.ForAction(action))
{
    public CourseAction Action { get; } = action;
}
