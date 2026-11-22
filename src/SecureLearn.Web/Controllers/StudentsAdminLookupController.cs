using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Features.Enrolments;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// Students Admin: minimal lookups for the enrolment screen. Offerings show code, title, year and term only; students show
/// id, name and university id only. No content, no email. Role policy only: a Students Admin has no course action.
/// </summary>
[ApiController]
[Route("api/students-admin")]
[Authorize(Policy = Policies.StudentsAdmin)]
public sealed class StudentsAdminLookupController(EnrolmentService enrolments) : ControllerBase
{
    [HttpGet("offerings")]
    public async Task<IActionResult> Offerings([FromQuery] ListEnrolmentOfferingsQuery query, CancellationToken cancellationToken) =>
        (await enrolments.ListOfferingsAsync(query, cancellationToken)).ToActionResult(this);

    [HttpGet("students")]
    public async Task<IActionResult> Students([FromQuery] StudentLookupQuery query, CancellationToken cancellationToken) =>
        (await enrolments.SearchStudentsAsync(query, cancellationToken)).ToActionResult(this);
}
