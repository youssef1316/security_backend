using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.MyOfferings;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>The offerings where the caller holds a valid TA or Lecturer row (read from the database). Role policy <c>CourseStaff</c>.</summary>
[ApiController]
[Route("api/staff/offerings")]
[Authorize(Policy = Policies.CourseStaff)]
public sealed class StaffOfferingsController(MyOfferingsService offerings) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] PageQuery query, CancellationToken cancellationToken) =>
        (await offerings.ListStaffOfferingsAsync(query, cancellationToken)).ToActionResult(this);
}
