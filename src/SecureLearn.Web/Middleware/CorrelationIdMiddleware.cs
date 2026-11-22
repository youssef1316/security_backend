using System.Text.RegularExpressions;
using Serilog.Context;

namespace SecureLearn.Web.Middleware;

/// <summary>
/// Gives every request a correlation id so one request can be followed through the logs, the audit table and the
/// error body the client sees. A client-supplied <c>X-Correlation-ID</c> is accepted only if it is short and made of
/// safe characters (blocks log injection via newlines or huge values); otherwise a fresh id is generated.
/// </summary>
internal sealed partial class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-ID";
    public const string ItemKey = "CorrelationId";

    private const int MinLength = 8;
    private const int MaxLength = 64;

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var incoming = context.Request.Headers[HeaderName].ToString();
        var correlationId = IsWellFormed(incoming) ? incoming : Guid.NewGuid().ToString("N");

        context.Items[ItemKey] = correlationId;
        // TraceIdentifier is what ASP.NET shows in its own logs and ProblemDetails; keep both the same.
        context.TraceIdentifier = correlationId;

        // OnStarting runs just before the response is sent, so the header survives the exception handler
        // (which clears response headers when it takes over).
        context.Response.OnStarting(static state =>
        {
            var (ctx, id) = ((HttpContext, string))state;
            ctx.Response.Headers[HeaderName] = id;
            return Task.CompletedTask;
        }, (context, correlationId));

        // Everything logged while this request runs carries CorrelationId.
        using (LogContext.PushProperty(ItemKey, correlationId))
        {
            await next(context);
        }
    }

    /// <summary>The id of the current request, or null outside a request that went through this middleware.</summary>
    public static string? Get(HttpContext context) =>
        context.Items.TryGetValue(ItemKey, out var value) ? value as string : null;

    /// <summary>Like <see cref="Get"/>, but falls back to ASP.NET's own trace id so error bodies always have an id.</summary>
    public static string GetOrTraceId(HttpContext context) => Get(context) ?? context.TraceIdentifier;

    internal static bool IsWellFormed(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length is >= MinLength and <= MaxLength
        && SafeId().IsMatch(value);

    // Letters, digits, dash, underscore and dot only.
    [GeneratedRegex("^[A-Za-z0-9._-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeId();
}
