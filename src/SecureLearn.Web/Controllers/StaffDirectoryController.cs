using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Features.Staff;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>Course Director: minimal lookup (id, name, university id) of people who can be staffed. No email.</summary>
[ApiController]
[Route("api/staff-directory")]
[Authorize(Policy = Policies.CourseDirector)]
public sealed class StaffDirectoryController(StaffService staff) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Search([FromQuery] StaffDirectoryQuery query, CancellationToken cancellationToken) =>
        (await staff.SearchDirectoryAsync(query, cancellationToken)).ToActionResult(this);
}
