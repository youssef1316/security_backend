namespace SecureLearn.Web.Middleware;

/// <summary>
/// Adds the browser-hardening headers to every response (guide section 15.2): nosniff, no framing, CSP, referrer and
/// permissions policies, and <c>Cache-Control: no-store</c> on <c>/api</c> so private data is never cached.
/// Headers are added in OnStarting (just before the response is sent) so they are also present on error responses
/// written by the exception handler, which clears earlier headers.
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    // 'wasm-unsafe-eval' is needed for Flutter's CanvasKit; 'unsafe-inline' for styles only (no inline scripts).
    // Change only together with the front-end guidelines.
    internal const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob:; font-src 'self'; connect-src 'self'; object-src 'none'; " +
        "base-uri 'self'; frame-ancestors 'none'; form-action 'self'";

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Response.OnStarting(static state =>
        {
            var ctx = (HttpContext)state;
            var headers = ctx.Response.Headers;

            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "DENY";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
            // TryAdd: a file download sets its own stricter "sandbox" policy and must keep it.
            headers.TryAdd("Content-Security-Policy", ContentSecurityPolicy);

            if (ctx.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
            {
                headers["Cache-Control"] = "no-store";
            }

            // Kestrel's own Server header is switched off in Program.cs; this covers any other host.
            headers.Remove("Server");
            return Task.CompletedTask;
        }, context);

        return next(context);
    }
}
