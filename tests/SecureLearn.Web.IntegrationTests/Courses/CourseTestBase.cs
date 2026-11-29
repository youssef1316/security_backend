using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Admin;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Courses;

/// <summary>
/// Helpers for the Course Director (S7) tests. Everything a director owns is created through the real API, so the
/// tests also prove that "creates a course, creates an offering" links the director the way the S5 check needs.
/// </summary>
public abstract class CourseTestBase(TestDatabaseFixture database) : AdminTestBase(database)
{
    protected const string DirectorEmail = "director.one@example.edu";

    protected Guid DepartmentId { get; private set; }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        DepartmentId = await SeedDepartmentAsync();
    }

    /// <summary>
    /// A Course Director with a global CourseDirector role, signed in. New courses take the director's PROFILE department, so by
    /// default the director gets the test department; pass <c>withDepartment: false</c> for a director without one.
    /// </summary>
    protected async Task<(ApiClient Client, Guid Id)> NewDirectorAsync(string email = DirectorEmail, bool withDepartment = true)
    {
        var (client, id) = await NewUserLoggedInAsync(email, RoleNames.CourseDirector);
        if (withDepartment)
        {
            await SetDepartmentAsync(id, DepartmentId);
        }

        return (client, id);
    }

    /// <summary>Sets the profile department of a user straight in the database.</summary>
    protected async Task SetDepartmentAsync(Guid userId, Guid? departmentId)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        user.UpdateProfile(user.FullName, user.UniversityId, departmentId);
        await db.SaveChangesAsync();
    }

    /// <summary>POST /api/courses (asserts 201) and returns the course id. The department is the caller's profile department.</summary>
    protected async Task<Guid> CreateCourseAsync(ApiClient client, string code = "CS101")
    {
        using var response = await client.PostAsync("/api/courses", new
        {
            code,
            title = "Introduction to Computing",
            credits = 15,
            description = "Basics.",
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await ApiClient.ReadAsync(response)).GetProperty("id").GetGuid();
    }

    /// <summary>POST /api/courses/{id}/offerings (asserts 201) and returns the offering id.</summary>
    protected async Task<Guid> CreateOfferingAsync(ApiClient client, Guid courseId, string academicYear = "2025/26", string term = "Semester 1", decimal? passingGrade = null)
    {
        using var response = await client.PostAsync($"/api/courses/{courseId}/offerings", new
        {
            academicYear,
            term,
            passingGrade,
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await ApiClient.ReadAsync(response)).GetProperty("id").GetGuid();
    }

    /// <summary>A person who can be staffed: an activated account with the global marker role.</summary>
    protected Task<Guid> NewStaffCandidateAsync(string email, string marker = RoleNames.TA, string fullName = "Tess Assistant", bool active = true) =>
        TestAccounts.CreateAsync(Factory, email, TestAccounts.StrongPassword, fullName, active, marker);

    protected async Task<CourseAccessDecision> AccessAsync(Guid userId, Guid offeringId, CourseAction action)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICourseAccessService>()
            .CheckAsync(userId, offeringId, action, CancellationToken.None);
    }

    protected async Task EnrolAsync(Guid studentId, Guid offeringId, EnrolmentStatus status = EnrolmentStatus.Active)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var enrolment = Enrolment.Enrol(studentId, offeringId, studentId, Factory.Clock.UtcNow);
        if (status != EnrolmentStatus.Active)
        {
            enrolment.ChangeStatus(status);
        }

        db.Enrolments.Add(enrolment);
        await db.SaveChangesAsync();
    }

    protected Task<UserRole> CourseRoleRowAsync(Guid userId, string role, Guid offeringId) =>
        QueryAsync(async db =>
        {
            var roleId = await db.Roles.Where(r => r.Name == role).Select(r => r.Id).SingleAsync();
            return await db.UserRoles.AsNoTracking().SingleAsync(r => r.UserId == userId && r.RoleId == roleId && r.ScopeId == offeringId);
        });

    protected static async Task<JsonElement> BodyAsync(HttpResponseMessage response) => await ApiClient.ReadAsync(response);

    protected static string[] RolesOf(JsonElement me) =>
        me.GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("role").GetString()!).ToArray();
}
