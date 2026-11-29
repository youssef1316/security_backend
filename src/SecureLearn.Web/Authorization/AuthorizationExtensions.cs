using Microsoft.AspNetCore.Authorization;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Web.Authorization;

internal static class AuthorizationExtensions
{
    /// <summary>
    /// Registers the policies, the course-scope handler and the access-denied result handler.
    /// Fallback policy: every endpoint needs a signed-in user unless it says [AllowAnonymous].
    /// </summary>
    public static IServiceCollection AddAppAuthorization(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();

            options.AddPolicy(Policies.Authenticated, p => p.RequireAuthenticatedUser());
            AddRolePolicy(options, Policies.Student, RoleNames.Student);
            AddRolePolicy(options, Policies.CourseStaff, RoleNames.TA, RoleNames.Lecturer);
            AddRolePolicy(options, Policies.Lecturer, RoleNames.Lecturer);
            AddRolePolicy(options, Policies.CourseDirector, RoleNames.CourseDirector);
            AddRolePolicy(options, Policies.StudentsAdmin, RoleNames.StudentsAdmin);
            AddRolePolicy(options, Policies.SystemAdmin, RoleNames.SystemAdmin);
            AddRolePolicy(options, Policies.GradebookReader, RoleNames.TA, RoleNames.Lecturer, RoleNames.CourseDirector);
            AddRolePolicy(options, Policies.DepartmentReader, RoleNames.CourseDirector, RoleNames.SystemAdmin);

            // One policy per course action: signed in + the database check for the offering in the route.
            foreach (var action in Enum.GetValues<CourseAction>())
            {
                options.AddPolicy(Policies.ForAction(action), p => p
                    .RequireAuthenticatedUser()
                    .AddRequirements(new CourseScopeRequirement(action)));
            }
        });

        // Scoped, because the handler uses the database through ICourseAccessService (one per request).
        services.AddScoped<IAuthorizationHandler, CourseScopeHandler>();

        // Singleton on purpose: the authorization middleware takes it in its constructor. It reaches request services
        // (audit logger, problem details) through HttpContext.RequestServices.
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, AccessDeniedResultHandler>();
        return services;
    }

    private static void AddRolePolicy(AuthorizationOptions options, string name, params string[] roles) =>
        options.AddPolicy(name, p => p.RequireAuthenticatedUser().RequireRole(roles));
}
