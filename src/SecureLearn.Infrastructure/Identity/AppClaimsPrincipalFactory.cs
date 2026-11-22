using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Identity;

/// <summary>
/// Builds the claims stored in the session ticket: user id, name, email, security stamp, the "must change password"
/// marker (only while the password is temporary) and the roles that are valid today. Replaces Identity's default factory because that one adds roles without looking at the validity window.
/// The claims are a coarse hint; course-level access is always re-checked in the database (S5).
/// </summary>
internal sealed class AppClaimsPrincipalFactory(
    UserManager<User> userManager,
    AppDbContext db,
    IClock clock,
    IOptions<IdentityOptions> options) : IUserClaimsPrincipalFactory<User>
{
    public async Task<ClaimsPrincipal> CreateAsync(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        var claimTypes = options.Value.ClaimsIdentity;
        var identity = new ClaimsIdentity(
            IdentityConstants.ApplicationScheme, claimTypes.UserNameClaimType, claimTypes.RoleClaimType);

        identity.AddClaim(new Claim(claimTypes.UserIdClaimType, user.Id.ToString()));
        identity.AddClaim(new Claim(claimTypes.UserNameClaimType, user.UserName ?? user.Email ?? string.Empty));
        if (!string.IsNullOrEmpty(user.Email))
        {
            identity.AddClaim(new Claim(claimTypes.EmailClaimType, user.Email));
        }

        // The stamp claim lets SecurityStampValidator notice a password change or deactivation within a minute.
        identity.AddClaim(new Claim(claimTypes.SecurityStampClaimType, await userManager.GetSecurityStampAsync(user)));

        // "Password change required" gate (D62): present only while the password is temporary. It is read from the
        // database here, i.e. at every login, at every password-change re-issue and at each 1-minute stamp re-check.
        if (user.MustChangePassword)
        {
            identity.AddClaim(new Claim(SessionClaims.MustChangePassword, "true"));
        }

        var assignments = await RoleQueries.GetValidAsync(db, user.Id, clock.UtcNow, CancellationToken.None);
        foreach (var roleName in assignments.Select(a => a.Role).Distinct(StringComparer.Ordinal))
        {
            identity.AddClaim(new Claim(claimTypes.RoleClaimType, roleName));
        }

        return new ClaimsPrincipal(identity);
    }
}
