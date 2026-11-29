using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Assignments;
using SecureLearn.Application.Features.Courses;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>Course Director: the offerings they direct (database-checked link, not the cookie) and a minimal assignment list per offering (D98).</summary>
[ApiController]
[Route("api/director/offerings")]
[Authorize(Policy = Policies.CourseDirector)]
public sealed class DirectorOfferingsController(CourseService courses, AssignmentService assignments) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] ListOfferingsQuery query, CancellationToken cancellationToken) =>
        (await courses.ListDirectedOfferingsAsync(query, cancellationToken)).ToActionResult(this);

    /// <summary>
    /// Changes the pass mark (percent of the course total) of an offering the caller directs. 200 with the offering; 404 when the
    /// caller does not direct it. Uses <c>AssignStaff</c> (Course Director of THIS offering only) as the "manage this offering" check,
    /// so the privilege matrix stays unchanged. Audited as <c>offering.passing_grade_change</c>.
    /// </summary>
    [HttpPatch("{offeringId:guid}/passing-grade")]
    [RequireCourseAction(CourseAction.AssignStaff)]
    public async Task<IActionResult> ChangePassingGrade(Guid offeringId, UpdatePassingGradeRequest request, CancellationToken cancellationToken) =>
        (await courses.ChangePassingGradeAsync(offeringId, request, cancellationToken)).ToActionResult(this);

    /// <summary>
    /// The assignments of an offering the caller directs, WITHOUT instructions (D98, B1). The normal list needs
    /// <c>ViewContent</c>, which the Course Director does not hold (separation of duties); this one needs
    /// <c>ViewSubmissions</c>, which they do, so they can find the ids to open the submissions of each assignment.
    /// </summary>
    [HttpGet("{offeringId:guid}/assignments")]
    [RequireCourseAction(CourseAction.ViewSubmissions)]
    public async Task<IActionResult> ListAssignments(Guid offeringId, [FromQuery] PageQuery query, CancellationToken cancellationToken) =>
        (await assignments.ListForDirectorAsync(offeringId, query, cancellationToken)).ToActionResult(this);
}
