using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Contracts;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>Anonymous entry points (csrf, login) and logout. CSRF is checked on every POST by the global filter.</summary>
[ApiController]
[Route("api/auth")]
public sealed class AuthController(AuthService auth, IAntiforgery antiforgery) : ControllerBase
{
    /// <summary>Issues the antiforgery cookie and the matching request token. Changes nothing on the server.</summary>
    [AllowAnonymous]
    [HttpGet("csrf")]
    public IActionResult Csrf() => Ok(new CsrfTokenResponse(antiforgery.GetAndStoreTokens(HttpContext).RequestToken!));

    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingExtensions.LoginPolicy)]
    [HttpPost("login")]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var result = await auth.LoginAsync(request, cancellationToken);
        return result.ToActionResult(this, me =>
        {
            // The request now runs as the signed-in user, so this token is bound to them (rotation after login).
            var tokens = antiforgery.GetAndStoreTokens(HttpContext);
            return Ok(new LoginResponse(me, tokens.RequestToken!));
        });
    }

    // Allowed while a password change is required (D62): a user with a temporary password must be able to leave.
    [AllowWhenPasswordChangeRequired]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken) =>
        (await auth.LogoutAsync(cancellationToken)).ToActionResult(this);
}
