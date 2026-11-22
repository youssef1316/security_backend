using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Submissions;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// A student's OWN submissions (role policy <c>Student</c>). The student is the signed-in user, never a route or query value:
/// another student's submission id is a plain 404. No offering id in the route, so there is no course-scope attribute here.
/// </summary>
[ApiController]
[Route("api/student/submissions")]
[Authorize(Policy = Policies.Student)]
public sealed class StudentSubmissionsController(SubmissionService submissions) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] PageQuery query, CancellationToken cancellationToken) =>
        (await submissions.ListMineAsync(query, cancellationToken)).ToActionResult(this);

    [HttpGet("{submissionId:guid}/download")]
    public async Task<IActionResult> Download(Guid submissionId, CancellationToken cancellationToken)
    {
        var result = await submissions.DownloadMineAsync(submissionId, cancellationToken);
        if (!result.IsSuccess)
        {
            return result.Error!.ToProblem(this);
        }

        var file = result.Value!;
        return this.Attachment(file.Content, file.ContentType, file.FileName);
    }
}
