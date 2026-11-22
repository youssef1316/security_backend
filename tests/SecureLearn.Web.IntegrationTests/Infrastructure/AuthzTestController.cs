using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Abstractions;
using SecureLearn.Web.Authorization;

namespace SecureLearn.Web.IntegrationTests.Infrastructure;

/// <summary>
/// Test-only routes (this assembly only, never in production code) that stand in for the real S6+ endpoints so the
/// policies and the access-denied handler can be exercised through the full pipeline. GET only: no CSRF token needed.
/// </summary>
[ApiController]
[Route("api/_authz")]
public sealed class AuthzTestController : ControllerBase
{
    // ----- course-scoped: the offering id comes from the route, the database decides -----

    [HttpGet("offerings/{offeringId:guid}/content")]
    [RequireCourseAction(CourseAction.ViewContent)]
    public IActionResult Content(Guid offeringId) => Ok(new { offeringId });

    [HttpGet("offerings/{offeringId:guid}/upload")]
    [RequireCourseAction(CourseAction.UploadMaterial)]
    public IActionResult Upload(Guid offeringId) => Ok(new { offeringId });

    [HttpGet("offerings/{offeringId:guid}/publish")]
    [RequireCourseAction(CourseAction.PublishGrade)]
    public IActionResult Publish(Guid offeringId) => Ok(new { offeringId });

    // A course action on a route with no {offeringId}: a coding mistake, which must deny (fail closed).
    [HttpGet("no-offering-in-route")]
    [RequireCourseAction(CourseAction.ViewContent)]
    public IActionResult NoOffering() => Ok();

    // ----- coarse role policies -----

    [HttpGet("student")]
    [Authorize(Policy = Policies.Student)]
    public IActionResult StudentOnly() => Ok();

    [HttpGet("staff")]
    [Authorize(Policy = Policies.CourseStaff)]
    public IActionResult StaffOnly() => Ok();

    [HttpGet("lecturer")]
    [Authorize(Policy = Policies.Lecturer)]
    public IActionResult LecturerOnly() => Ok();

    [HttpGet("director")]
    [Authorize(Policy = Policies.CourseDirector)]
    public IActionResult DirectorOnly() => Ok();

    [HttpGet("students-admin")]
    [Authorize(Policy = Policies.StudentsAdmin)]
    public IActionResult StudentsAdminOnly() => Ok();

    [HttpGet("system-admin")]
    [Authorize(Policy = Policies.SystemAdmin)]
    public IActionResult SystemAdminOnly() => Ok();

    // ----- no attribute: the fallback policy (any signed-in user) applies -----

    [HttpGet("open")]
    public IActionResult Open() => Ok();
}
