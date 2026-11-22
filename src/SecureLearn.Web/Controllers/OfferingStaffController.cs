using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Features.Staff;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// Course Director: TA / Lecturer staff of one offering. Two gates: the role policy <c>CourseDirector</c> (coarse, from the
/// cookie) and <c>AssignStaff</c> on the offering in the route (database: the caller must direct THIS offering, else 404).
/// </summary>
[ApiController]
[Route("api/offerings/{offeringId:guid}/staff")]
[Authorize(Policy = Policies.CourseDirector)]
public sealed class OfferingStaffController(StaffService staff) : ControllerBase
{
    [HttpGet]
    [RequireCourseAction(CourseAction.AssignStaff)]
    public async Task<IActionResult> List(Guid offeringId, CancellationToken cancellationToken) =>
        (await staff.ListAsync(offeringId, cancellationToken)).ToActionResult(this);

    /// <summary>Assigns a TA or Lecturer. 201; 409 when the person is an active/completed student of this offering (D44).</summary>
    [HttpPost]
    [RequireCourseAction(CourseAction.AssignStaff)]
    public async Task<IActionResult> Assign(Guid offeringId, AssignStaffRequest request, CancellationToken cancellationToken) =>
        (await staff.AssignAsync(offeringId, request, cancellationToken))
        .ToActionResult(this, created => StatusCode(StatusCodes.Status201Created, created));

    /// <summary>Ends the assignment now (<c>valid_until = now</c>). 204.</summary>
    [HttpDelete("{userId:guid}/{role}")]
    [RequireCourseAction(CourseAction.AssignStaff)]
    public async Task<IActionResult> Revoke(Guid offeringId, Guid userId, string role, CancellationToken cancellationToken) =>
        (await staff.RevokeAsync(offeringId, userId, role, cancellationToken)).ToActionResult(this);
}
