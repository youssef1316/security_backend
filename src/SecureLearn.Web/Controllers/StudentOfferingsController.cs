using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.MyOfferings;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>A student's own offerings: active and completed enrolments (completed ones are marked read-only, D43). Role policy <c>Student</c>.</summary>
[ApiController]
[Route("api/student/offerings")]
[Authorize(Policy = Policies.Student)]
public sealed class StudentOfferingsController(MyOfferingsService offerings) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] PageQuery query, CancellationToken cancellationToken) =>
        (await offerings.ListStudentOfferingsAsync(query, cancellationToken)).ToActionResult(this);
}
