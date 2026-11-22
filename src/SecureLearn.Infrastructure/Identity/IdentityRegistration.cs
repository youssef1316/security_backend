using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Identity;

internal static class IdentityRegistration
{
    public const string SessionCookieName = "__Host-lms_session";

    /// <summary>Identity (password + lockout rules), the cookie session, and the auth ports.</summary>
    public static IServiceCollection AddIdentityAndSessions(this IServiceCollection services)
    {
        // ---- Identity core: no UI, no email. Rules are the guide's section 9.1 ----
        services.AddIdentityCore<User>(o =>
            {
                o.Password.RequiredLength = 12;
                o.Password.RequireDigit = true;
                o.Password.RequireLowercase = true;
                o.Password.RequireUppercase = true;
                o.Password.RequireNonAlphanumeric = true;
                o.Password.RequiredUniqueChars = 4;
                o.Lockout.AllowedForNewUsers = true;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                o.User.RequireUniqueEmail = true;
                o.SignIn.RequireConfirmedAccount = false; // accounts are created by an admin with a temporary password
            })
            .AddRoles<Role>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager()
            .AddPasswordValidator<UserDataPasswordValidator>()
            .AddClaimsPrincipalFactory<AppClaimsPrincipalFactory>();

        // Keep the .NET default hasher (PBKDF2-HMAC-SHA512 with a high iteration count). Do not lower it.
        services.Configure<PasswordHasherOptions>(o => o.CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3);

        // The security stamp is re-checked at most once a minute (password change / deactivation takes effect fast).
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));

        // ---- Cookie session ----
        services.AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddCookie(IdentityConstants.ApplicationScheme, o =>
            {
                o.Cookie.Name = SessionCookieName;               // __Host- prefix: Secure, Path=/, no Domain
                o.Cookie.HttpOnly = true;                        // JavaScript cannot read it
                o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                o.Cookie.SameSite = SameSiteMode.Strict;
                o.Cookie.Path = "/";
                o.ExpireTimeSpan = TimeSpan.FromMinutes(30);     // idle timeout, renewed on activity
                o.SlidingExpiration = true;

                // An API answers with status codes, never a redirect to a login page.
                o.Events.OnRedirectToLogin = ctx =>
                {
                    ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                o.Events.OnRedirectToAccessDenied = ctx =>
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
                o.Events.OnValidatePrincipal = KeepSessionClaimAsync;
            });

        services.AddSingleton<SessionTicketStore>();
        services.AddOptions<CookieAuthenticationOptions>(IdentityConstants.ApplicationScheme)
            .Configure<SessionTicketStore>((o, store) => o.SessionStore = store);

        // ---- Ports used by the Application layer ----
        services.AddScoped<IClientContext, ClientContext>();
        services.AddScoped<IAccountGateway, AccountGateway>();
        services.AddScoped<ISessionGateway, SessionGateway>();
        services.AddScoped<IAdminAccountGateway, AdminAccountGateway>();
        services.AddScoped<ILoginAttemptRecorder, LoginAttemptRecorder>();

        return services;
    }

    // SecurityStampValidator rebuilds the principal from the database about once a minute; the rebuilt one has no
    // session-id claim, so copy it over from the principal that came out of the ticket.
    private static async Task KeepSessionClaimAsync(CookieValidatePrincipalContext context)
    {
        var sessionClaim = context.Principal?.FindFirst(SessionClaims.SessionId);
        await SecurityStampValidator.ValidatePrincipalAsync(context);

        if (sessionClaim is not null
            && context.Principal?.Identity is System.Security.Claims.ClaimsIdentity identity
            && !identity.HasClaim(c => c.Type == SessionClaims.SessionId))
        {
            identity.AddClaim(new System.Security.Claims.Claim(SessionClaims.SessionId, sessionClaim.Value));
        }
    }
}
