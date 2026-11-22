using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Submissions;
using SecureLearn.Application.Features.Uploads;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;
using SecureLearn.Web.Uploads;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// Submissions inside one offering. A student submits with <c>SubmitWork</c> (an ACTIVE enrolment; a completed student is
/// linked read-only and gets 403, D43) plus the coarse <c>Student</c> role gate. TA, Lecturer and Course Director list and
/// download with <c>ViewSubmissions</c>. A Students Admin or System Admin gets 403.
/// </summary>
[ApiController]
[Route("api/offerings/{offeringId:guid}")]
public sealed class SubmissionsController(SubmissionService submissions, IOptions<UploadOptions> uploadOptions) : ControllerBase
{
    /// <summary>
    /// Multipart submit: exactly one file part (text fields, if any, come before it and are ignored; nothing after the file).
    /// 201 with the new attempt (<c>attemptNo</c> = previous + 1, <c>isLate</c> from the server clock); 400 for a refused
    /// file; 413 over the size limit; 404 when the assignment is not in this offering. CSRF and the <c>upload</c> rate limit
    /// apply; every refusal writes an <c>upload.rejected</c> audit row.
    /// </summary>
    [HttpPost("assignments/{assignmentId:guid}/submissions")]
    [Authorize(Policy = Policies.Student)]
    [RequireCourseAction(CourseAction.SubmitWork)]
    [EnableRateLimiting(RateLimitingExtensions.UploadPolicy)]
    [DisableFormValueModelBinding]
    public async Task<IActionResult> Submit(Guid offeringId, Guid assignmentId, CancellationToken cancellationToken)
    {
        MultipartUploadReader.ApplyBodyLimit(HttpContext, uploadOptions.Value.MaxRequestBytes);

        var upload = await MultipartUploadReader.ReadAsync(Request, cancellationToken);
        return (await submissions.SubmitAsync(offeringId, assignmentId, upload.File, cancellationToken))
            .ToActionResult(this, created => StatusCode(StatusCodes.Status201Created, created));
    }

    /// <summary>The submissions of one assignment with their grades (drafts included: staff only), paged.</summary>
    [HttpGet("assignments/{assignmentId:guid}/submissions")]
    [RequireCourseAction(CourseAction.ViewSubmissions)]
    public async Task<IActionResult> List(Guid offeringId, Guid assignmentId, [FromQuery] PageQuery query, CancellationToken cancellationToken) =>
        (await submissions.ListForAssignmentAsync(offeringId, assignmentId, query, cancellationToken)).ToActionResult(this);

    /// <summary>Streams the submitted file as an attachment, with the same safe headers as a material download.</summary>
    [HttpGet("submissions/{submissionId:guid}/download")]
    [RequireCourseAction(CourseAction.ViewSubmissions)]
    public async Task<IActionResult> Download(Guid offeringId, Guid submissionId, CancellationToken cancellationToken)
    {
        var result = await submissions.DownloadAsync(offeringId, submissionId, cancellationToken);
        if (!result.IsSuccess)
        {
            return result.Error!.ToProblem(this);
        }

        var file = result.Value!;
        return this.Attachment(file.Content, file.ContentType, file.FileName);
    }
}
