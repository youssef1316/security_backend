using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Gradebook;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// The read-only gradebook of one offering: one row per student, one cell per assignment, the overall grade and Pass / Fail.
/// Coarse policy <c>GradebookReader</c> (TA, Lecturer, Course Director; any other role is 403, D57) plus scope <c>ViewGradebook</c>
/// (not linked to the offering = 404, linked but not allowed = 403). Draft marks are included only for TA / Lecturer of the offering,
/// decided on the server (the Course Director never gets a draft).
/// </summary>
[ApiController]
[Route("api/offerings/{offeringId:guid}")]
public sealed class GradebookController(GradebookService gradebook) : ControllerBase
{
    /// <summary>The gradebook, paged by student (<c>?page=&amp;pageSize=</c>, size 1..100). A GET: it changes nothing and writes no audit row.</summary>
    [HttpGet("gradebook")]
    [Authorize(Policy = Policies.GradebookReader)]
    [RequireCourseAction(CourseAction.ViewGradebook)]
    public async Task<IActionResult> Get(Guid offeringId, [FromQuery] PageQuery query, CancellationToken cancellationToken) =>
        (await gradebook.GetAsync(offeringId, query, cancellationToken)).ToActionResult(this);
}
