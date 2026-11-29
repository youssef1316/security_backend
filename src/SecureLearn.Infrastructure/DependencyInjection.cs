using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Application.Abstractions;
using SecureLearn.Infrastructure.Auditing;
using SecureLearn.Infrastructure.Content;
using SecureLearn.Infrastructure.Courses;
using SecureLearn.Infrastructure.Identity;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Infrastructure.Persistence.Interceptors;
using SecureLearn.Infrastructure.Reports;
using SecureLearn.Infrastructure.Security;
using SecureLearn.Infrastructure.Seed;
using SecureLearn.Infrastructure.Storage;
using SecureLearn.Infrastructure.Time;

namespace SecureLearn.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Registers EF Core, Identity stores, repositories, storage and logging. Called once from Program.cs.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddSingleton<IClock, SystemClock>();

        // ICurrentUser reads the signed-in user from the HTTP request; scoped = one per request.
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, CurrentUser>();

        services.AddSingleton<SoftDeleteInterceptor>();
        services.AddSingleton<TimestampInterceptor>();

        // The runtime connection is the restricted lms_app account (ConnectionStrings:Default). It is read when the
        // DbContext is first created, so the app can still start (e.g. /healthz) before secrets are configured.
        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            var connectionString = configuration.GetConnectionString("Default");
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    "ConnectionStrings:Default is not set. Set it with: dotnet user-secrets set \"ConnectionStrings:Default\" \"<lms_app connection string>\" --project src/SecureLearn.Web");
            }

            options
                .UseNpgsql(connectionString, npgsql => npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
                .UseSnakeCaseNamingConvention()
                // Order matters: soft delete converts Deleted to Modified, then the timestamp stamps UpdatedAt.
                .AddInterceptors(sp.GetRequiredService<SoftDeleteInterceptor>(), sp.GetRequiredService<TimestampInterceptor>());
        });

        // One audit writer (same-save Add + independent WriteNowAsync) and the course-scope decision service.
        services.AddScoped<IAuditLogger, AuditLogger>();
        services.AddScoped<ICourseAccessService, CourseAccessService>();
        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<ICourseDirectorGateway, CourseDirectorGateway>();
        services.AddScoped<IOfferingHandoverGateway, OfferingHandoverGateway>();
        services.AddScoped<IStaffAssignmentGateway, StaffAssignmentGateway>();
        services.AddScoped<IEnrolmentGateway, EnrolmentGateway>();
        services.AddScoped<IAutoEnrolmentGateway, AutoEnrolmentGateway>();
        services.AddScoped<IReferenceDataGateway, ReferenceDataGateway>();
        services.AddScoped<IMaterialGateway, MaterialGateway>();
        services.AddScoped<IAssignmentGateway, AssignmentGateway>();
        services.AddScoped<IAnnouncementGateway, AnnouncementGateway>();
        services.AddScoped<IMyOfferingsGateway, MyOfferingsGateway>();
        services.AddScoped<ISubmissionGateway, SubmissionGateway>();
        services.AddScoped<IGradeGateway, GradeGateway>();
        services.AddScoped<IGradebookGateway, GradebookGateway>();
        services.AddScoped<ICompletionGateway, CompletionGateway>();
        services.AddScoped<ISecurityReportGateway, SecurityReportGateway>();
        services.AddScoped<IAccessReportGateway, AccessReportGateway>();
        services.AddFileStorage();

        services.AddIdentityAndSessions();
        services.AddScoped<RoleSeeder>();
        services.AddScoped<BootstrapAdminSeeder>();
        services.AddScoped<DemoReferenceDataSeeder>();
        services.AddScoped<DemoDataSeeder>();

        return services;
    }
}
