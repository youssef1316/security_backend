using SecureLearn.Application.Abstractions;

namespace SecureLearn.Web.Middleware;

/// <summary>
/// Runs just before authentication on <c>POST /api/auth/login</c>: any session cookie the browser sends is ended and
/// ignored, so a login always creates a NEW session. Without this the cookie handler would renew the presented
/// session in place, and an attacker who planted their own session cookie in a victim's browser would own the
/// victim's session after the victim logs in (session fixation).
/// </summary>
internal sealed class SessionRotationMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (HttpMethods.IsPost(context.Request.Method)
            && context.Request.Path.Equals("/api/auth/login", StringComparison.OrdinalIgnoreCase))
        {
            // Resolved only here: every other request (e.g. /healthz) must not need the database services.
            var sessions = context.RequestServices.GetRequiredService<ISessionGateway>();
            await sessions.EndPresentedSessionAsync(context.RequestAborted);
        }

        await next(context);
    }
}
