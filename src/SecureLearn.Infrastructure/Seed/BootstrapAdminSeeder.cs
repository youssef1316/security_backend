using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Seed;

/// <summary>
/// Creates the very first System Admin when none exists, from two settings the developer puts in user-secrets:
/// <c>Bootstrap:AdminEmail</c> and <c>Bootstrap:AdminInitialPassword</c> (design D64). Development ONLY: in any other
/// environment it creates nothing and says so. The initial password must pass the normal password rules (it is checked
/// first; a failure logs the rule CODES only) and is stored hashed with "must change password" set and a 72 h expiry,
/// so the first login forces a new password. The password is never logged, audited or kept anywhere else, and there is
/// deliberately no default value in code or appsettings.
/// </summary>
internal sealed class BootstrapAdminSeeder(
    UserManager<User> users,
    RoleManager<Role> roles,
    AppDbContext db,
    IClock clock,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<BootstrapAdminSeeder> logger)
{
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var systemAdminRole = await roles.FindByNameAsync(RoleNames.SystemAdmin)
            ?? throw new InvalidOperationException("Roles must be seeded before the bootstrap admin.");

        if (await db.UserRoles.AnyAsync(ur => ur.RoleId == systemAdminRole.Id, cancellationToken))
        {
            return; // a System Admin already exists: nothing to do, never create a second bootstrap account
        }

        if (!environment.IsDevelopment())
        {
            // Production bootstrap is an infrastructure-phase item; until then no environment but Development creates an admin.
            logger.LogWarning("No System Admin exists, but bootstrap is Development-only, so none was created.");
            return;
        }

        var email = configuration["Bootstrap:AdminEmail"]?.Trim();
        var password = configuration["Bootstrap:AdminInitialPassword"];
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
        {
            // Names of the missing settings only, never a value.
            logger.LogWarning(
                "No System Admin exists and Bootstrap:AdminEmail and/or Bootstrap:AdminInitialPassword is not set, so none was created.");
            return;
        }

        if (await users.FindByEmailAsync(email) is not null)
        {
            logger.LogWarning("Bootstrap:AdminEmail belongs to an existing user that is not a System Admin; leaving it unchanged.");
            return;
        }

        var admin = User.Create(email, "System Administrator", universityId: null, departmentId: null);

        // Check every password rule BEFORE creating anything, so a weak password leaves no half-made account and the
        // warning can list which rules failed (codes such as PasswordTooShort, never the password itself).
        var failedRules = new List<string>();
        foreach (var validator in users.PasswordValidators)
        {
            var check = await validator.ValidateAsync(users, admin, password);
            failedRules.AddRange(check.Errors.Select(e => e.Code));
        }

        if (failedRules.Count > 0)
        {
            logger.LogWarning(
                "Bootstrap:AdminInitialPassword does not meet the password rules, so no System Admin was created. Failed rules: {Rules}",
                string.Join(", ", failedRules.Distinct(StringComparer.Ordinal)));
            return;
        }

        admin.RequireInitialPasswordChange(clock.UtcNow + TemporaryPasswordPolicy.Lifetime);
        var created = await users.CreateAsync(admin, password);
        if (!created.Succeeded)
        {
            throw new InvalidOperationException(
                $"Could not create the bootstrap admin: {string.Join("; ", created.Errors.Select(e => e.Code))}");
        }

        db.UserRoles.Add(UserRole.Global(admin.Id, systemAdminRole.Id, assignedBy: null, validFrom: clock.UtcNow));
        await db.SaveChangesAsync(cancellationToken);

        logger.LogWarning(
            "Bootstrap System Admin created. Log in with the configured initial password within {Hours} hours; it must be changed at first login.",
            (int)TemporaryPasswordPolicy.Lifetime.TotalHours);
    }
}
