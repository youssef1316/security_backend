using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace SecureLearn.Web.Extensions;

/// <summary>
/// Rate limiting (guide section 15.5): a global limit plus the named policies <c>login</c>, <c>password</c> and
/// <c>upload</c>. Every request is counted per client IP (after forwarded headers). The limits come from the
/// <c>RateLimiting</c> configuration section with the guide's values as defaults, so tests can set tiny limits and
/// provoke a 429 without waiting.
/// </summary>
internal static class RateLimitingExtensions
{
    public const string LoginPolicy = "login";
    public const string PasswordPolicy = "password";
    public const string UploadPolicy = "upload";

    public static IServiceCollection AddAppRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(_ => { });
        // Configured lazily (when the limiter is first built) so the final configuration, including test overrides, is used.
        services.AddOptions<RateLimiterOptions>().Configure<IConfiguration, ILoggerFactory>((options, configuration, loggerFactory) =>
        {
            var logger = loggerFactory.CreateLogger("RateLimiting");
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            var global = Read(configuration, "Global", permit: 300, windowSeconds: 60);
            var login = Read(configuration, "Login", permit: 5, windowSeconds: 60);
            var password = Read(configuration, "Password", permit: 5, windowSeconds: 15 * 60);
            var upload = Read(configuration, "Upload", permit: 20, windowSeconds: 10 * 60);

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
                RateLimitPartition.GetFixedWindowLimiter(ClientIp(ctx), _ => FixedWindow(global)));

            options.AddPolicy(LoginPolicy, ctx => RateLimitPartition.GetSlidingWindowLimiter(ClientIp(ctx), _ =>
                new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = login.Permit,
                    Window = login.Window,
                    SegmentsPerWindow = 6,
                    QueueLimit = 0,
                }));
            options.AddPolicy(PasswordPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(ClientIp(ctx), _ => FixedWindow(password)));
            options.AddPolicy(UploadPolicy, ctx => RateLimitPartition.GetFixedWindowLimiter(ClientIp(ctx), _ => FixedWindow(upload)));

            options.OnRejected = (context, _) =>
            {
                var http = context.HttpContext;
                // Fixed-window leases know when to retry; sliding-window leases do not, so fall back to the policy's window.
                var policyName = http.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
                var window = policyName switch
                {
                    LoginPolicy => login.Window,
                    PasswordPolicy => password.Window,
                    UploadPolicy => upload.Window,
                    _ => global.Window,
                };
                var wait = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? retryAfter : window;
                http.Response.Headers.RetryAfter = ((int)Math.Ceiling(wait.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);

                // Route template only: never the query string (it could hold secrets).
                var route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "(none)";
                logger.LogWarning("rate_limited client={ClientIp} route={Route}", ClientIp(http), route);
                return ValueTask.CompletedTask;
            };
        });
        return services;
    }

    private static (int Permit, TimeSpan Window) Read(IConfiguration configuration, string name, int permit, int windowSeconds)
    {
        var section = configuration.GetSection($"RateLimiting:{name}");
        return (section.GetValue("PermitLimit", permit), TimeSpan.FromSeconds(section.GetValue("WindowSeconds", windowSeconds)));
    }

    private static FixedWindowRateLimiterOptions FixedWindow((int Permit, TimeSpan Window) limit) =>
        new() { PermitLimit = limit.Permit, Window = limit.Window, QueueLimit = 0 };

    // The client address after UseForwardedHeaders. Null (in-memory tests) shares one bucket called "unknown".
    private static string ClientIp(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
