using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>The signed-in user's own profile, password and sessions. Needs a session (the global fallback policy).</summary>
[ApiController]
[Route("api/me")]
public sealed class MeController(MeService me) : ControllerBase
{
    // Both "me" routes below are allowed while a password change is required (D62); every other route is blocked then.
    [AllowWhenPasswordChangeRequired]
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        (await me.GetMeAsync(cancellationToken)).ToActionResult(this);

    [AllowWhenPasswordChangeRequired]
    [EnableRateLimiting(RateLimitingExtensions.PasswordPolicy)]
    [HttpPost("password")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken cancellationToken) =>
        (await me.ChangePasswordAsync(request, cancellationToken)).ToActionResult(this);

    [HttpGet("sessions")]
    public async Task<IActionResult> Sessions(CancellationToken cancellationToken) =>
        (await me.ListSessionsAsync(cancellationToken)).ToActionResult(this);

    [HttpDelete("sessions/{id:guid}")]
    public async Task<IActionResult> RevokeSession(Guid id, CancellationToken cancellationToken) =>
        (await me.RevokeSessionAsync(id, cancellationToken)).ToActionResult(this);
}
