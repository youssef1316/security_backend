using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Materials;
using SecureLearn.Application.Features.Uploads;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;
using SecureLearn.Web.Uploads;
using ApiErrors = SecureLearn.Application.Common.Errors; // 'Errors' alone would resolve to the namespace SecureLearn.Web.Errors

namespace SecureLearn.Web.Controllers;

/// <summary>
/// Course materials of one offering. List and download need <c>ViewContent</c> (students, also completed ones, TA, Lecturer;
/// a student only sees materials that are not hidden and whose <c>visible_from</c> has passed). Upload and delete need <c>UploadMaterial</c> (TA,
/// Lecturer) plus the coarse <c>CourseStaff</c> role gate. A Course Director, Students Admin or System Admin gets 403.
/// </summary>
[ApiController]
[Route("api/offerings/{offeringId:guid}/materials")]
public sealed class MaterialsController(MaterialService materials, IOptions<UploadOptions> uploadOptions) : ControllerBase
{
    [HttpGet]
    [RequireCourseAction(CourseAction.ViewContent)]
    public async Task<IActionResult> List(Guid offeringId, [FromQuery] PageQuery query, CancellationToken cancellationToken) =>
        (await materials.ListAsync(offeringId, query, cancellationToken)).ToActionResult(this);

    /// <summary>
    /// Multipart upload: optional text fields <c>title</c>, <c>visibleFrom</c>, <c>week</c> (1..12) and <c>hidden</c> (true/false)
    /// FIRST, then exactly one file part (nothing after it). 201 with the material; 400 for a refused file; 413 over the size limit. CSRF and the <c>upload</c> rate
    /// limit apply. Every refusal writes an <c>upload.rejected</c> audit row.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = Policies.CourseStaff)]
    [RequireCourseAction(CourseAction.UploadMaterial)]
    [EnableRateLimiting(RateLimitingExtensions.UploadPolicy)]
    [DisableFormValueModelBinding]
    public async Task<IActionResult> Upload(Guid offeringId, CancellationToken cancellationToken)
    {
        MultipartUploadReader.ApplyBodyLimit(HttpContext, uploadOptions.Value.MaxRequestBytes);

        var upload = await MultipartUploadReader.ReadAsync(Request, cancellationToken);
        upload.Fields.TryGetValue("title", out var title);

        DateTimeOffset? visibleFrom = null;
        if (upload.Fields.TryGetValue("visibleFrom", out var visibleText) && !string.IsNullOrWhiteSpace(visibleText))
        {
            if (!DateTimeOffset.TryParse(visibleText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
            {
                return InvalidField("visibleFrom", "'Visible From' must be an ISO-8601 date and time.");
            }

            visibleFrom = parsed;
        }

        int? week = null;
        if (upload.Fields.TryGetValue("week", out var weekText) && !string.IsNullOrWhiteSpace(weekText))
        {
            if (!int.TryParse(weekText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedWeek))
            {
                return InvalidField("week", "'Week' must be a whole number.");
            }

            week = parsedWeek;
        }

        var hidden = false;
        if (upload.Fields.TryGetValue("hidden", out var hiddenText) && !string.IsNullOrWhiteSpace(hiddenText))
        {
            if (!bool.TryParse(hiddenText.Trim(), out hidden))
            {
                return InvalidField("hidden", "'Hidden' must be true or false.");
            }
        }

        return (await materials.UploadAsync(offeringId, new UploadMaterialRequest(title, visibleFrom, week, hidden), upload.File, cancellationToken))
            .ToActionResult(this, created => StatusCode(StatusCodes.Status201Created, created));
    }

    /// <summary>
    /// Streams the file as an attachment. Headers: <c>Content-Disposition: attachment</c> with a safe RFC 5987 name,
    /// <c>X-Content-Type-Options: nosniff</c>, <c>Content-Security-Policy: sandbox</c>, and the content type detected at upload.
    /// </summary>
    [HttpGet("{materialId:guid}/download")]
    [RequireCourseAction(CourseAction.ViewContent)]
    public async Task<IActionResult> Download(Guid offeringId, Guid materialId, CancellationToken cancellationToken)
    {
        var result = await materials.DownloadAsync(offeringId, materialId, cancellationToken);
        if (!result.IsSuccess)
        {
            return result.Error!.ToProblem(this);
        }

        var file = result.Value!;
        return this.Attachment(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>
    /// Hides a material from students or shows it again (<c>{ "hidden": true|false }</c>). 200 with the material. TA / Lecturer
    /// only (<c>UploadMaterial</c>): a Course Director gets 403. Audited as <c>material.visibility_change</c>.
    /// </summary>
    [HttpPatch("{materialId:guid}/visibility")]
    [Authorize(Policy = Policies.CourseStaff)]
    [RequireCourseAction(CourseAction.UploadMaterial)]
    public async Task<IActionResult> SetVisibility(Guid offeringId, Guid materialId, SetMaterialVisibilityRequest request, CancellationToken cancellationToken) =>
        (await materials.SetVisibilityAsync(offeringId, materialId, request, cancellationToken)).ToActionResult(this);

    /// <summary>Soft delete (the stored file is kept). 204; 404 for another offering's material.</summary>
    [HttpDelete("{materialId:guid}")]
    [Authorize(Policy = Policies.CourseStaff)]
    [RequireCourseAction(CourseAction.UploadMaterial)]
    public async Task<IActionResult> Delete(Guid offeringId, Guid materialId, CancellationToken cancellationToken) =>
        (await materials.DeleteAsync(offeringId, materialId, cancellationToken)).ToActionResult(this);

    private IActionResult InvalidField(string field, string message) =>
        ApiErrors.Validation(
                "material.invalid", "The upload fields are not valid.",
                new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = [message] })
            .ToProblem(this);
}
