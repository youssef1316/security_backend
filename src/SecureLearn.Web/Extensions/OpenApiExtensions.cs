using Microsoft.OpenApi;

namespace SecureLearn.Web.Extensions;

/// <summary>
/// Development-only API docs (design decision D99): the OpenAPI document at <c>/openapi/v1.json</c> and Swagger UI at
/// <c>/swagger</c>. Neither is registered outside Development, so production never describes its own routes.
/// Swagger UI calls the API from the same origin, so the session and antiforgery cookies work as they do for the
/// front end. State-changing calls still need the X-XSRF-TOKEN header: take the token from GET /api/auth/csrf
/// (and again from the login reply, which rotates it) and paste it under "Authorize".
/// </summary>
internal static class OpenApiExtensions
{
    internal const string DocumentPath = "/openapi/v1.json";
    internal const string UiPrefix = "swagger";
    private const string CsrfScheme = "csrf";

    /// <summary>Registers the OpenAPI document generator, in Development only.</summary>
    public static void AddDevOnlyOpenApi(this IServiceCollection services, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);

        if (!environment.IsDevelopment())
        {
            return;
        }

        services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "SecureLearn API";
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[CsrfScheme] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.ApiKey,
                In = ParameterLocation.Header,
                Name = "X-XSRF-TOKEN",
                Description = "Antiforgery token from GET /api/auth/csrf (refresh it after login).",
            };
            document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(CsrfScheme, document)] = [] }];
            return Task.CompletedTask;
        }));
    }

    /// <summary>Serves Swagger UI, in Development only. Static files only, so it runs before authentication.</summary>
    public static IApplicationBuilder UseDevOnlySwaggerUi(this IApplicationBuilder app, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(environment);

        return environment.IsDevelopment()
            ? app.UseSwaggerUI(options =>
            {
                options.SwaggerEndpoint(DocumentPath, "SecureLearn API v1");
                options.RoutePrefix = UiPrefix;
            })
            : app;
    }

    /// <summary>Maps the OpenAPI document, in Development only. Anonymous so Swagger UI can load it before login.</summary>
    public static void MapDevOnlyOpenApi(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi(DocumentPath).AllowAnonymous();
        }
    }
}
