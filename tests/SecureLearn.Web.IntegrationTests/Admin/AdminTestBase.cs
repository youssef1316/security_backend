using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Admin;

/// <summary>Shared helpers for the System Admin (S6) tests: a signed-in admin client, JSON helpers, a department.</summary>
public abstract class AdminTestBase(TestDatabaseFixture database) : AuthTestBase(database)
{
    protected const string AdminEmail = "root.admin@example.edu";

    protected static readonly HttpMethod Patch = HttpMethod.Patch;

    /// <summary>Creates a System Admin with a password and signs in.</summary>
    protected async Task<(ApiClient Client, Guid Id)> NewAdminAsync(string email = AdminEmail)
    {
        var id = await TestAccounts.CreateAsync(Factory, email, TestAccounts.StrongPassword, "Root Admin", true, RoleNames.SystemAdmin);
        var client = NewClient();
        (await client.LoginAsync(email, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        return (client, id);
    }

    /// <summary>Creates a user with a password (and global roles) and signs in.</summary>
    protected async Task<(ApiClient Client, Guid Id)> NewUserLoggedInAsync(string email, params string[] roles)
    {
        var id = await TestAccounts.CreateAsync(Factory, email, TestAccounts.StrongPassword, "Some Person", true, roles);
        var client = NewClient();
        (await client.LoginAsync(email, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        return (client, id);
    }

    /// <summary>POST /api/admin/users and return the parsed body (asserts 201).</summary>
    protected static async Task<JsonElement> CreateUserAsync(ApiClient admin, string email, string fullName = "New Person", string? role = "Student", string? universityId = null)
    {
        using var response = await admin.PostAsync("/api/admin/users", new { email, fullName, role, universityId });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await ApiClient.ReadAsync(response);
    }

    protected static Guid IdOf(JsonElement created) => created.GetProperty("user").GetProperty("id").GetGuid();

    protected async Task<Guid> SeedDepartmentAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var department = Department.Create("CS", "Computer Science", "Science", Factory.Clock.UtcNow);
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        return department.Id;
    }

    protected static async Task<string> CodeOf(HttpResponseMessage response) =>
        (await ApiClient.ReadAsync(response)).GetProperty("code").GetString()!;
}
