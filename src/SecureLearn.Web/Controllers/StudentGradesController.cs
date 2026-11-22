using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Grades;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// A student's own PUBLISHED grades (role policy <c>Student</c>), also for offerings the student has completed (D43). A draft
/// is never returned.
/// </summary>
[ApiController]
[Route("api/student/grades")]
[Authorize(Policy = Policies.Student)]
public sealed class StudentGradesController(GradeService grades) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] PageQuery query, CancellationToken cancellationToken) =>
        (await grades.ListMineAsync(query, cancellationToken)).ToActionResult(this);
}
