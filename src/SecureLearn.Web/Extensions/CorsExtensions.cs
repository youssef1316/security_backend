using Microsoft.AspNetCore.Cors.Infrastructure;

namespace SecureLearn.Web.Extensions;

/// <summary>
/// Development-only CORS (design decision D1). The Flutter dev server (https://localhost:5173) calls the API
/// (http://localhost:5080) from another origin. Production is same-origin and must have NO CORS at all, so:
/// the policy is registered only in Development, and the app refuses to start anywhere else if
/// <c>Cors:DevOrigins</c> is set.
/// </summary>
internal static class CorsExtensions
{
    internal const string ConfigKey = "Cors:DevOrigins";
    internal const string PolicyName = "DevOnly";

    /// <summary>Throws outside Development when dev origins are configured; registers the policy in Development.</summary>
    public static void AddDevOnlyCors(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var origins = ReadOrigins(configuration);

        if (!environment.IsDevelopment())
        {
            if (origins.Length > 0)
            {
                // Message names the setting only; it never prints the configured values.
                throw new InvalidOperationException(
                    $"'{ConfigKey}' is set but the environment is '{environment.EnvironmentName}'. " +
                    "Dev-only CORS must never run outside Development. Remove the setting.");
            }

            return;
        }

        foreach (var origin in origins)
        {
            ValidateOrigin(origin);
        }

        services.AddCors(options => options.AddPolicy(PolicyName, policy =>
        {
            policy
                .WithOrigins(origins) // exact origins, no wildcard
                .AllowCredentials() // cookies; incompatible with "*" on purpose
                .WithHeaders("Content-Type", "X-XSRF-TOKEN", "If-Match") // If-Match: the Course Director grade edit (S10)
                .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE")
                .WithExposedHeaders("X-Correlation-ID", "ETag") // ETag: the grade version a client sends back as If-Match
                .SetPreflightMaxAge(TimeSpan.FromMinutes(10));
        }));
    }

    /// <summary>Adds the CORS middleware, in Development only.</summary>
    public static IApplicationBuilder UseDevOnlyCors(this IApplicationBuilder app, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(environment);

        return environment.IsDevelopment() ? app.UseCors(PolicyName) : app;
    }

    private static string[] ReadOrigins(IConfiguration configuration)
    {
        var section = configuration.GetSection(ConfigKey);
        var fromArray = section.GetChildren().Select(c => c.Value).Where(v => !string.IsNullOrWhiteSpace(v));
        var single = string.IsNullOrWhiteSpace(section.Value) ? [] : new[] { section.Value };
        return [.. fromArray.Concat(single).Select(v => v!.Trim())];
    }

    private static void ValidateOrigin(string origin)
    {
        // An origin is scheme + host (+ port) only: no wildcard, no path, no query.
        var valid = Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                    && uri.AbsolutePath == "/"
                    && string.IsNullOrEmpty(uri.Query)
                    && string.IsNullOrEmpty(uri.Fragment)
                    && !origin.EndsWith('/')
                    && !origin.Contains('*', StringComparison.Ordinal);
        if (!valid)
        {
            throw new InvalidOperationException(
                $"'{ConfigKey}' contains an invalid origin. Use exact origins like https://localhost:5173 (no wildcard, path or trailing slash).");
        }
    }
}
