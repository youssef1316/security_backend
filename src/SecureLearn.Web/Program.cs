using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.HttpOverrides;
using Serilog;
using SecureLearn.Application;
using SecureLearn.Infrastructure;
using SecureLearn.Infrastructure.Seed;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Background;
using SecureLearn.Web.Errors;
using SecureLearn.Web.Extensions;
using SecureLearn.Web.Filters;
using SecureLearn.Web.Logging;
using SecureLearn.Web.Middleware;
using System.Security.Claims;

var builder = WebApplication.CreateBuilder(args);

// ---- Logging: Serilog, configured from appsettings ("Serilog" section: levels, console JSON, rolling file) ----
// The enrichers are added in code because they are code, not settings. The masking enricher goes last so it sees
// every property (including those added by LogContext).
builder.Host.UseSerilog((context, services, logger) => logger
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .Enrich.With<SensitiveDataMaskingEnricher>());

// ---- Kestrel: no "Server: Kestrel" header (do not advertise the stack) ----
builder.WebHost.ConfigureKestrel(options =>
{
    options.AddServerHeader = false;
    // Request bodies are small (1 MB) everywhere EXCEPT the upload actions, which raise their own limit to
    // Uploads:MaxBytes plus the multipart envelope (MultipartUploadReader.ApplyBodyLimit). D72.
    options.Limits.MaxRequestBodySize = 1024 * 1024;
});

// ---- Layers ----
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

// ---- MVC controllers, validation filter, JSON conventions (camelCase is the default; enums as strings) ----
builder.Services
    .AddControllers(options =>
    {
        options.Filters.Add<ValidationFilter>();
        // CSRF: every POST/PUT/PATCH/DELETE must carry a valid X-XSRF-TOKEN (GET/HEAD/OPTIONS are skipped, so GETs
        // must never change state). A missing or wrong token answers 400.
        options.Filters.Add<AntiforgeryValidationFilter>();
    })
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// ---- Antiforgery: token in the X-XSRF-TOKEN header, secret half in a __Host- cookie ----
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-XSRF-TOKEN";
    options.Cookie.Name = "__Host-lms_af";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
});

// ---- Authorization: every endpoint needs a signed-in user unless it says [AllowAnonymous] (login, csrf,
// /healthz). Role policies, one policy per course action, the database-backed course-scope handler and
// the access-denied logging/404 handler are registered in Authorization/AuthorizationExtensions. Cookie
// authentication itself is registered in AddInfrastructure (Identity + SessionTicketStore). ----
builder.Services.AddAppAuthorization();

// ---- Rate limiting: global + login/password/upload policies, per client IP, limits from configuration ----
builder.Services.AddAppRateLimiting();

// ---- Errors: ProblemDetails everywhere, with the correlation id and never the exception ----
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    context.ProblemDetails.Extensions["correlationId"] = CorrelationIdMiddleware.GetOrTraceId(context.HttpContext);
    context.ProblemDetails.Extensions.Remove("exception");
});
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// ---- HSTS (applied outside Development only, see the pipeline below) ----
builder.Services.AddHsts(options =>
{
    options.MaxAge = TimeSpan.FromDays(365);
    options.IncludeSubDomains = true;
});

// ---- Forwarded headers: only trusted proxies (loopback by default) may set the client IP. The Cloudflare
// CF-Connecting-IP handling comes with the infrastructure phase. ----
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
});

// ---- Data Protection: keys saved to a folder so they survive restarts (cookies/antiforgery need stable keys).
// Dev: ./keys (git-ignored). The path is resolved lazily so it follows the final configuration. ----
builder.Services.AddDataProtection().SetApplicationName("SecureLearn");
builder.Services.AddOptions<KeyManagementOptions>().Configure<IConfiguration, IHostEnvironment, ILoggerFactory>(
    (options, configuration, environment, loggerFactory) =>
    {
        var configured = configuration["DataProtection:KeysPath"];
        var path = Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? "./keys" : configured, environment.ContentRootPath);
        if (!Directory.Exists(path))
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(path);
            }
            else
            {
                // Owner-only folder (the keys protect the cookies).
                Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        options.XmlRepository = new FileSystemXmlRepository(new DirectoryInfo(path), loggerFactory);
    });

// ---- Daily automatic completion of enrolments (semester over, grades published, total >= passing grade).
// Switch off with Completion:RunDaily=false. Rules live in CompletionService; this only schedules them. ----
builder.Services.AddHostedService<CompletionBackgroundService>();

// ---- Dev-only CORS (D1): registered in Development, startup throws elsewhere if Cors:DevOrigins is set ----
builder.Host.ConfigureServices((context, services) =>
    services.AddDevOnlyCors(context.Configuration, context.HostingEnvironment));

// ---- Dev-only API docs (D99): OpenAPI document + Swagger UI, never registered outside Development ----
builder.Services.AddDevOnlyOpenApi(builder.Environment);

var app = builder.Build();

// ---- Middleware pipeline (order matters; guide section 15.1) ----
app.UseForwardedHeaders();                              // trusted proxy -> real client IP
app.UseMiddleware<CorrelationIdMiddleware>();           // id for every request, in logs + error bodies
app.UseExceptionHandler();                              // GlobalExceptionHandler -> ProblemDetails
app.UseStatusCodePages();                               // empty 4xx/5xx replies get a ProblemDetails body too
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();                                      // HTTPS-only promise, never in Development
}

app.UseMiddleware<SecurityHeadersMiddleware>();         // CSP, nosniff, DENY, no-store on /api ...
app.UseDevOnlySwaggerUi(app.Environment);                // /swagger, Development only (D99)
app.UseSerilogRequestLogging(options =>
{
    // Probes are noise: log /healthz at Verbose so Information-level logs stay readable.
    options.GetLevel = (httpContext, _, exception) =>
        exception is null && httpContext.Request.Path.StartsWithSegments("/healthz", StringComparison.Ordinal)
            ? Serilog.Events.LogEventLevel.Verbose
            : Serilog.Events.LogEventLevel.Information;
    options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
    {
        // Never log query strings, headers or bodies.
        diagnosticContext.Set("UserId", httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier));
        diagnosticContext.Set("ClientIp", httpContext.Connection.RemoteIpAddress?.ToString());
    };
});
// Static files + SPA fallback (Flutter build in wwwroot) are added in the infrastructure phase.
app.UseRouting();
app.UseDevOnlyCors(app.Environment);                    // Development only (D1)
app.UseRateLimiter();                                   // 429 before any authentication work (guide 15.1)
app.UseMiddleware<SessionRotationMiddleware>();           // login starts a new session, never reuses a presented one
app.UseAuthentication();                                // session cookie -> user (SessionTicketStore)
app.UseMiddleware<PasswordChangeGateMiddleware>();      // temporary password: only /me, /me/password, logout, csrf until changed (D62)
app.UseAuthorization();                                 // fallback policy + role/course-action policies; denials are logged
app.UseAntiforgery();
app.MapControllers();
app.MapDevOnlyOpenApi();                                // /openapi/v1.json, Development only (D99)
// anonymous, no body detail, no DB call, no CSRF
app.MapGet("/healthz", () => Results.Text("ok")).AllowAnonymous().DisableAntiforgery();

// Unknown /api/* answers 404 ProblemDetails, never an HTML page. Mapped last so real routes win. The fallback
// authorization policy applies to it: an anonymous caller gets 401 (does not learn which routes exist), a
// signed-in caller gets 404.
app.Map("/api/{**rest}", () => Results.Problem(
    statusCode: StatusCodes.Status404NotFound,
    title: "Not found.",
    type: "https://httpstatuses.io/404"));

// Roles + bootstrap admin (only when Seeding:RunAtStartup is true and a connection string exists).
await app.Services.SeedDatabaseAsync();

await app.RunAsync();

// Makes the auto-generated Program class visible to WebApplicationFactory in integration tests.
public partial class Program;
