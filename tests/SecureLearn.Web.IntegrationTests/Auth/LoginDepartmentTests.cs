using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Auth;

/// <summary>
/// The login answer carries the profile department like <c>GET /api/me</c> does (<c>departmentId</c> / <c>departmentName</c>),
/// so a Course Director's client knows the department without a reload. Everything is unique per call (the database is shared and
/// never emptied, D25).
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class LoginDepartmentTests(TestDatabaseFixture database) : AuthTestBase(database)
{
    private static string UniqueEmail(string prefix) => $"{prefix}.{Guid.NewGuid():N}@example.edu";

    private async Task<(Guid Id, string Name)> SetDepartmentAsync(Guid userId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var code = $"L{Guid.NewGuid():N}"[..9].ToUpperInvariant();
        var department = Department.Create(code, $"Dept {code}", "Science", Factory.Clock.UtcNow);
        db.Departments.Add(department);
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        user.ChangeDepartment(department.Id);
        await db.SaveChangesAsync();
        return (department.Id, department.Name);
    }

    [DbFact]
    public async Task A_directors_login_response_includes_the_department_id_and_name_like_me_does()
    {
        var email = UniqueEmail("director");
        var userId = await TestAccounts.CreateAsync(Factory, email, TestAccounts.StrongPassword, "Dee Director", true, RoleNames.CourseDirector);
        var (departmentId, departmentName) = await SetDepartmentAsync(userId);
        using var client = NewClient();

        using var response = await client.LoginAsync(email, TestAccounts.StrongPassword);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = (await ApiClient.ReadAsync(response)).GetProperty("user");
        user.GetProperty("departmentId").GetGuid().ShouldBe(departmentId);
        user.GetProperty("departmentName").GetString().ShouldBe(departmentName);
        user.GetProperty("roles")[0].GetProperty("role").GetString().ShouldBe(RoleNames.CourseDirector);

        // The same two values as GET /api/me.
        var me = await ApiClient.ReadAsync(await client.GetAsync("/api/me"));
        me.GetProperty("departmentId").GetGuid().ShouldBe(departmentId);
        me.GetProperty("departmentName").GetString().ShouldBe(departmentName);
    }

    [DbFact]
    public async Task A_login_without_a_department_has_null_department_fields()
    {
        var email = UniqueEmail("student");
        await TestAccounts.CreateAsync(Factory, email, TestAccounts.StrongPassword, "Sam Student", true, RoleNames.Student);
        using var client = NewClient();

        using var response = await client.LoginAsync(email, TestAccounts.StrongPassword);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = (await ApiClient.ReadAsync(response)).GetProperty("user");
        user.TryGetProperty("departmentId", out var departmentId).ShouldBeTrue("departmentId is part of the login user");
        user.TryGetProperty("departmentName", out var departmentName).ShouldBeTrue("departmentName is part of the login user");
        departmentId.ValueKind.ShouldBe(JsonValueKind.Null);
        departmentName.ValueKind.ShouldBe(JsonValueKind.Null);
    }
}
