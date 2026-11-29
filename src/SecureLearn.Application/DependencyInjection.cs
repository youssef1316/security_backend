using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Application.Features.Admin;
using SecureLearn.Application.Features.Announcements;
using SecureLearn.Application.Features.Assignments;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Application.Features.Completion;
using SecureLearn.Application.Features.Courses;
using SecureLearn.Application.Features.Departments;
using SecureLearn.Application.Features.Enrolments;
using SecureLearn.Application.Features.Gradebook;
using SecureLearn.Application.Features.Grades;
using SecureLearn.Application.Features.Materials;
using SecureLearn.Application.Features.MyOfferings;
using SecureLearn.Application.Features.Security;
using SecureLearn.Application.Features.Staff;
using SecureLearn.Application.Features.Submissions;
using SecureLearn.Application.Features.Uploads;

namespace SecureLearn.Application;

public static class DependencyInjection
{
    /// <summary>Registers Application-layer services and validators. Called once from Program.cs.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Finds every AbstractValidator<T> in this assembly. The web layer's ValidationFilter then runs them.
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly, includeInternalTypes: true);

        // Scoped = one instance per HTTP request.
        services.AddScoped<AuthService>();
        services.AddScoped<MeService>();
        services.AddScoped<DirectorHandover>();
        services.AddScoped<AdminUserService>();
        services.AddScoped<AdminRoleService>();
        services.AddScoped<CourseService>();
        services.AddScoped<StaffService>();
        services.AddScoped<EnrolmentService>();
        services.AddScoped<DepartmentAutoEnrolment>();
        services.AddScoped<DepartmentService>();
        services.AddScoped<UploadIntake>();
        services.AddScoped<MaterialService>();
        services.AddScoped<AssignmentService>();
        services.AddScoped<AnnouncementService>();
        services.AddScoped<MyOfferingsService>();
        services.AddScoped<SubmissionService>();
        services.AddScoped<CompletionService>();
        services.AddScoped<GradeService>();
        services.AddScoped<GradebookService>();
        services.AddScoped<SecurityReportService>();
        services.AddScoped<AccessReportService>();

        return services;
    }
}
