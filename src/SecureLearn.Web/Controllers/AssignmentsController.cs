using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Assignments;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// Assignments of one offering. Listing needs <c>ViewContent</c> (students, also completed ones, TA, Lecturer); creating and
/// updating need <c>CreateAssignment</c> (TA, Lecturer) plus the coarse <c>CourseStaff</c> role gate. The offering comes from the route.
/// </summary>
[ApiController]
[Route("api/offerings/{offeringId:guid}/assignments")]
public sealed class AssignmentsController(AssignmentService assignments) : ControllerBase
{
    [HttpGet]
    [RequireCourseAction(CourseAction.ViewContent)]
    public async Task<IActionResult> List(Guid offeringId, [FromQuery] PageQuery query, CancellationToken cancellationToken) =>
        (await assignments.ListAsync(offeringId, query, cancellationToken)).ToActionResult(this);

    [HttpPost]
    [Authorize(Policy = Policies.CourseStaff)]
    [RequireCourseAction(CourseAction.CreateAssignment)]
    public async Task<IActionResult> Create(Guid offeringId, CreateAssignmentRequest request, CancellationToken cancellationToken) =>
        (await assignments.CreateAsync(offeringId, request, cancellationToken))
        .ToActionResult(this, created => StatusCode(StatusCodes.Status201Created, created));

    /// <summary>PUT replaces the assignment's fields. 404 when the assignment belongs to another offering.</summary>
    [HttpPut("{assignmentId:guid}")]
    [Authorize(Policy = Policies.CourseStaff)]
    [RequireCourseAction(CourseAction.CreateAssignment)]
    public async Task<IActionResult> Update(Guid offeringId, Guid assignmentId, UpdateAssignmentRequest request, CancellationToken cancellationToken) =>
        (await assignments.UpdateAsync(offeringId, assignmentId, request, cancellationToken)).ToActionResult(this);
}
