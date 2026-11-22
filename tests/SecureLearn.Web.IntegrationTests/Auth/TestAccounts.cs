using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Infrastructure.Seed;
using SecureLearn.Web.IntegrationTests.Infrastructure;

namespace SecureLearn.Web.IntegrationTests.Auth;

/// <summary>Creates users straight in the test database (through Identity, so passwords are hashed like in the app).</summary>
public static class TestAccounts
{
    /// <summary>Meets the password rules and contains no name/email/common-password fragment of the test users.</summary>
    public const string StrongPassword = "Giraffe-Lamp-Table-47!";

    public const string OtherStrongPassword = "Walnut-Harbour-Sketch-92#";

    /// <summary>Runs the role seeder (the tables are empty at the start of every test).</summary>
    public static async Task SeedRolesAsync(AppFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<RoleSeeder>().SeedAsync();
    }

    public static Task<Guid> CreateAsync(
        AppFactory factory, string email, string? password = StrongPassword, string fullName = "Test Person",
        bool active = true, params string[] roles) =>
        CreateCoreAsync(factory, email, password, fullName, active, null, roles);

    /// <summary>An account whose password is temporary: it must be changed at first login and stops working for login at <paramref name="expiresAt"/>.</summary>
    public static Task<Guid> CreateWithTemporaryPasswordAsync(
        AppFactory factory, string email, DateTimeOffset expiresAt, string password = StrongPassword,
        string fullName = "Test Person", params string[] roles) =>
        CreateCoreAsync(factory, email, password, fullName, true, expiresAt, roles);

    private static async Task<Guid> CreateCoreAsync(
        AppFactory factory, string email, string? password, string fullName, bool active, DateTimeOffset? temporaryUntil, string[] roles)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var user = User.Create(email, fullName, null, null);
        if (!active)
        {
            user.Deactivate();
        }

        if (temporaryUntil is { } expiresAt)
        {
            user.RequireInitialPasswordChange(expiresAt);
        }

        var result = password is null ? await users.CreateAsync(user) : await users.CreateAsync(user, password);
        result.Succeeded.ShouldBeTrue(string.Join("; ", result.Errors.Select(e => e.Code)));

        foreach (var name in roles)
        {
            var role = await roleManager.FindByNameAsync(name) ?? throw new InvalidOperationException($"Role {name} is not seeded.");
            db.UserRoles.Add(UserRole.Global(user.Id, role.Id, null, DateTimeOffset.UtcNow.AddMinutes(-1)));
        }

        await db.SaveChangesAsync();
        return user.Id;
    }
}
