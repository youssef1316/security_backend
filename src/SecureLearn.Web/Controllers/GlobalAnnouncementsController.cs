using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Announcements;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// System-wide announcements. Any signed-in user reads them (it is not course content, so every role may, also the
/// administrators). Only a System Admin posts or deletes them (D73: the guide does not say who).
/// </summary>
[ApiController]
[Route("api/announcements/global")]
public sealed class GlobalAnnouncementsController(AnnouncementService announcements) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] PageQuery query, CancellationToken cancellationToken) =>
        (await announcements.ListGlobalAsync(query, cancellationToken)).ToActionResult(this);

    [HttpPost]
    [Authorize(Policy = Policies.SystemAdmin)]
    public async Task<IActionResult> Create(CreateAnnouncementRequest request, CancellationToken cancellationToken) =>
        (await announcements.CreateGlobalAsync(request, cancellationToken))
        .ToActionResult(this, created => StatusCode(StatusCodes.Status201Created, created));

    [HttpDelete("{announcementId:guid}")]
    [Authorize(Policy = Policies.SystemAdmin)]
    public async Task<IActionResult> Delete(Guid announcementId, CancellationToken cancellationToken) =>
        (await announcements.DeleteGlobalAsync(announcementId, cancellationToken)).ToActionResult(this);
}
