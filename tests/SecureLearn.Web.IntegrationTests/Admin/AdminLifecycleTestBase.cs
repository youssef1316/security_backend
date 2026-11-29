using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Admin;

/// <summary>
/// Helpers for the account-lifecycle tests (Course Director at creation, assignable Lecturer, delete). The tests write into a
/// shared database that is never emptied (D25), so EVERYTHING here is unique per call (emails, department and course codes) and
/// no assertion counts rows it did not create itself.
/// </summary>
public abstract class AdminLifecycleTestBase(TestDatabaseFixture database) : AdminTestBase(database)
{
    // Offering dates come from the semester, so these years are far enough in the past / future to be stable.
    protected const string ActiveYear = "2090/91";
    protected const string EndedYear = "2001/02";

    protected static string UniqueEmail(string prefix) => $"{prefix}.{Guid.NewGuid():N}@example.edu";

    /// <summary>Eight upper-case hex characters: a code that is unique per call and valid for departments and courses.</summary>
    protected static string UniqueCode(string prefix) => $"{prefix}{Guid.NewGuid():N}"[..(prefix.Length + 8)].ToUpperInvariant();

    protected async Task<(ApiClient Client, Guid Id)> NewUniqueAdminAsync()
    {
        var email = UniqueEmail("admin");
        var id = await TestAccounts.CreateAsync(Factory, email, TestAccounts.StrongPassword, "Root Admin", true, RoleNames.SystemAdmin);
        var client = NewClient();
        (await client.LoginAsync(email, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        return (client, id);
    }

    protected async Task<Guid> NewDepartmentAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var department = Department.Create(UniqueCode("D"), "Test Department", "Science", Factory.Clock.UtcNow);
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        return department.Id;
    }

    protected async Task SetDepartmentAsync(Guid userId, Guid? departmentId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        user.UpdateProfile(user.FullName, user.UniversityId, departmentId);
        await db.SaveChangesAsync();
    }

    /// <summary>A signed-in Course Director whose profile department is <paramref name="departmentId"/>.</summary>
    protected async Task<(ApiClient Client, Guid Id)> NewDirectorInAsync(Guid departmentId)
    {
        var (client, id) = await NewUserLoggedInAsync(UniqueEmail("director"), RoleNames.CourseDirector);
        await SetDepartmentAsync(id, departmentId);
        return (client, id);
    }

    /// <summary>POST /api/courses then POST /api/courses/{id}/offerings as the director (the course takes the director's department).</summary>
    protected static async Task<(Guid CourseId, Guid OfferingId)> NewOfferingAsync(ApiClient director, string academicYear = ActiveYear, string term = "Semester 1")
    {
        using var course = await director.PostAsync("/api/courses", new { code = UniqueCode("C"), title = "Intro to Testing", credits = 15, description = "Basics." });
        course.StatusCode.ShouldBe(HttpStatusCode.Created, await course.Content.ReadAsStringAsync());
        var courseId = (await ApiClient.ReadAsync(course)).GetProperty("id").GetGuid();

        using var offering = await director.PostAsync($"/api/courses/{courseId}/offerings", new { academicYear, term });
        offering.StatusCode.ShouldBe(HttpStatusCode.Created, await offering.Content.ReadAsStringAsync());
        return (courseId, (await ApiClient.ReadAsync(offering)).GetProperty("id").GetGuid());
    }

    protected Task<Guid> DirectorOfAsync(Guid offeringId) =>
        QueryAsync(db => db.CourseOfferings.AsNoTracking().Where(o => o.Id == offeringId).Select(o => o.CourseDirectorId).SingleAsync());

    protected Task<User> UserIncludingDeletedAsync(Guid userId) =>
        QueryAsync(db => db.Users.IgnoreQueryFilters().AsNoTracking().SingleAsync(u => u.Id == userId));

    /// <summary>Gives the user a course-scope row of <paramref name="role"/> on the offering (as the staff routes would).</summary>
    protected async Task AddCourseRoleAsync(Guid userId, string role, Guid offeringId, Guid assignedBy)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var roleId = await db.Roles.Where(r => r.Name == role).Select(r => r.Id).SingleAsync();
        db.UserRoles.Add(UserRole.ForOffering(userId, roleId, offeringId, assignedBy, Factory.Clock.UtcNow, null));
        await db.SaveChangesAsync();
    }

    protected Task<List<UserRole>> RoleRowsAsync(Guid userId) =>
        QueryAsync(db => db.UserRoles.AsNoTracking().Where(r => r.UserId == userId).ToListAsync());

    protected Task<string?> SecurityStampOfAsync(Guid userId) =>
        QueryAsync(db => db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => u.Id == userId).Select(u => u.SecurityStamp).SingleAsync());

    protected static string[] StringsOf(JsonDocument document, string property) =>
        document.RootElement.GetProperty(property).EnumerateArray().Select(e => e.GetString()!).ToArray();
}
