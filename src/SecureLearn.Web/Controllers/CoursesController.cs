using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Features.Courses;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// Course Director: create a course and add offerings to it. Coarse gate = role policy <c>CourseDirector</c>; the service
/// then re-checks the global role in the database and that the course belongs to the caller (else 404).
/// </summary>
[ApiController]
[Route("api/courses")]
[Authorize(Policy = Policies.CourseDirector)]
public sealed class CoursesController(CourseService courses) : ControllerBase
{
    /// <summary>Creates a course owned by the signed-in director, in the director's own profile department. 201; 422 <c>course_director.no_department</c> without one.</summary>
    [HttpPost]
    public async Task<IActionResult> Create(CreateCourseRequest request, CancellationToken cancellationToken) =>
        (await courses.CreateCourseAsync(request, cancellationToken))
        .ToActionResult(this, created => StatusCode(StatusCodes.Status201Created, created));

    /// <summary>Creates an offering (director = the caller, dates calculated from the semester) and links the caller to it. 201.</summary>
    [HttpPost("{courseId:guid}/offerings")]
    public async Task<IActionResult> CreateOffering(Guid courseId, CreateOfferingRequest request, CancellationToken cancellationToken) =>
        (await courses.CreateOfferingAsync(courseId, request, cancellationToken))
        .ToActionResult(this, created => StatusCode(StatusCodes.Status201Created, created));
}
