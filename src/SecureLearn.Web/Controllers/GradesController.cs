using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Features.Grades;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// Grading inside one offering. Every route stacks a coarse role policy with the course action (a wrong role is 403, D57):
/// <c>PUT</c> a draft = TA / Lecturer (<c>AssignGrade</c>); publish (single and bulk) = Lecturer only (<c>PublishGrade</c>);
/// <c>PATCH</c> a published grade = Course Director only (<c>EditGrade</c>, <c>If-Match</c> required). Every response that
/// carries one grade also carries its <c>ETag</c>.
/// </summary>
[ApiController]
[Route("api/offerings/{offeringId:guid}")]
public sealed class GradesController(GradeService grades) : ControllerBase
{
    /// <summary>Creates or updates the DRAFT grade of a submission. 409 when the grade is already published.</summary>
    [HttpPut("submissions/{submissionId:guid}/grade")]
    [Authorize(Policy = Policies.CourseStaff)]
    [RequireCourseAction(CourseAction.AssignGrade)]
    public async Task<IActionResult> Assign(Guid offeringId, Guid submissionId, AssignGradeRequest request, CancellationToken cancellationToken) =>
        WithETag(await grades.AssignAsync(offeringId, submissionId, request, cancellationToken));

    /// <summary>
    /// Changes a PUBLISHED grade. Needs <c>If-Match</c> with the grade's ETag: missing = 428, malformed = 400, stale = 409.
    /// A draft = 409 (the director does not grade drafts).
    /// </summary>
    [HttpPatch("submissions/{submissionId:guid}/grade")]
    [Authorize(Policy = Policies.CourseDirector)]
    [RequireCourseAction(CourseAction.EditGrade)]
    public async Task<IActionResult> Edit(Guid offeringId, Guid submissionId, EditGradeRequest request, CancellationToken cancellationToken) =>
        WithETag(await grades.EditAsync(offeringId, submissionId, Request.Headers.IfMatch.ToString(), request, cancellationToken));

    /// <summary>Publishes one draft grade. Lecturer only; 404 without a grade; 409 when already published.</summary>
    [HttpPost("submissions/{submissionId:guid}/grade/publish")]
    [Authorize(Policy = Policies.Lecturer)]
    [RequireCourseAction(CourseAction.PublishGrade)]
    public async Task<IActionResult> Publish(Guid offeringId, Guid submissionId, CancellationToken cancellationToken) =>
        WithETag(await grades.PublishAsync(offeringId, submissionId, cancellationToken));

    /// <summary>Publishes every draft grade of the assignment, all or nothing, one audit row per grade. Lecturer only.</summary>
    [HttpPost("assignments/{assignmentId:guid}/grades/publish")]
    [Authorize(Policy = Policies.Lecturer)]
    [RequireCourseAction(CourseAction.PublishGrade)]
    public async Task<IActionResult> PublishAll(Guid offeringId, Guid assignmentId, CancellationToken cancellationToken) =>
        (await grades.PublishAllAsync(offeringId, assignmentId, cancellationToken)).ToActionResult(this);

    private IActionResult WithETag(SecureLearn.Application.Common.Result<GradeDto> result)
    {
        if (result.IsSuccess)
        {
            Response.Headers.ETag = result.Value!.Etag;
        }

        return result.ToActionResult(this);
    }
}
