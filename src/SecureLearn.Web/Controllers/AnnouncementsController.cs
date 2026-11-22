using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Announcements;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// Announcements of one offering: list needs <c>ViewContent</c>; post and delete need <c>ManageAnnouncements</c> (TA, Lecturer)
/// plus the coarse <c>CourseStaff</c> role gate.
/// </summary>
[ApiController]
[Route("api/offerings/{offeringId:guid}/announcements")]
public sealed class AnnouncementsController(AnnouncementService announcements) : ControllerBase
{
    [HttpGet]
    [RequireCourseAction(CourseAction.ViewContent)]
    public async Task<IActionResult> List(Guid offeringId, [FromQuery] PageQuery query, CancellationToken cancellationToken) =>
        (await announcements.ListForOfferingAsync(offeringId, query, cancellationToken)).ToActionResult(this);

    [HttpPost]
    [Authorize(Policy = Policies.CourseStaff)]
    [RequireCourseAction(CourseAction.ManageAnnouncements)]
    public async Task<IActionResult> Create(Guid offeringId, CreateAnnouncementRequest request, CancellationToken cancellationToken) =>
        (await announcements.CreateForOfferingAsync(offeringId, request, cancellationToken))
        .ToActionResult(this, created => StatusCode(StatusCodes.Status201Created, created));

    /// <summary>Soft delete. 204; 404 when the announcement is not one of this offering's.</summary>
    [HttpDelete("{announcementId:guid}")]
    [Authorize(Policy = Policies.CourseStaff)]
    [RequireCourseAction(CourseAction.ManageAnnouncements)]
    public async Task<IActionResult> Delete(Guid offeringId, Guid announcementId, CancellationToken cancellationToken) =>
        (await announcements.DeleteForOfferingAsync(offeringId, announcementId, cancellationToken)).ToActionResult(this);
}
