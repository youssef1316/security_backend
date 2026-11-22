using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Seed;

/// <summary>Makes sure the six fixed roles exist. Safe to run any number of times (only missing roles are added).</summary>
internal sealed class RoleSeeder(RoleManager<Role> roles, ILogger<RoleSeeder> logger)
{
    private static readonly (string Name, string Description)[] Definitions =
    [
        (RoleNames.Student, "Enrolled learner: sees course content for own offerings and submits work."),
        (RoleNames.TA, "Teaching assistant: uploads material, creates assignments and drafts grades for assigned offerings."),
        (RoleNames.Lecturer, "Lecturer: everything a TA does, and publishes grades for assigned offerings."),
        (RoleNames.CourseDirector, "Course director: creates courses and offerings, staffs them and corrects grades for own offerings."),
        (RoleNames.StudentsAdmin, "Students admin: enrols students into offerings. No access to course content or grades."),
        (RoleNames.SystemAdmin, "System admin: creates accounts, assigns privileged roles and reads security reports. No course content or grades."),
    ];

    public async Task SeedAsync()
    {
        foreach (var (name, description) in Definitions)
        {
            if (await roles.RoleExistsAsync(name))
            {
                continue;
            }

            var result = await roles.CreateAsync(Role.Create(name, description));
            if (result.Succeeded)
            {
                logger.LogInformation("Seeded role {Role}.", name);
            }
            else if (!await roles.RoleExistsAsync(name)) // a parallel start may have created it first: that is fine
            {
                throw new InvalidOperationException(
                    $"Could not create role {name}: {string.Join("; ", result.Errors.Select(e => e.Code))}");
            }
        }
    }
}
