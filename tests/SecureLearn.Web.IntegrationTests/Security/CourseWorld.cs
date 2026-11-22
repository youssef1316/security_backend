using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Infrastructure;

namespace SecureLearn.Web.IntegrationTests.Security;

/// <summary>
/// A small university written straight into the test database: one department, two courses with one offering each
/// (A and B, run by two different course directors). Tests then add users, role rows and enrolments with exact
/// validity windows. Roles must already be seeded (AuthTestBase does that).
/// </summary>
public sealed class CourseWorld
{
    private readonly AppFactory _factory;

    private CourseWorld(AppFactory factory) => _factory = factory;

    public Guid OfferingA { get; private set; }
    public Guid OfferingB { get; private set; }
    public Guid DirectorA { get; private set; }
    public Guid DirectorB { get; private set; }
    public Guid CourseA { get; private set; }

    /// <summary>Test "now": the movable clock the app uses. Role windows are built around it.</summary>
    public DateTimeOffset Now => ((DbAppFactory)_factory).Clock.UtcNow;

    public static async Task<CourseWorld> CreateAsync(DbAppFactory factory)
    {
        var world = new CourseWorld(factory);
        world.DirectorA = await world.NewUserAsync("director.a@example.edu");
        world.DirectorB = await world.NewUserAsync("director.b@example.edu");

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var department = Department.Create("CS", "Computer Science", "Science", world.Now);
        db.Departments.Add(department);
        var courseA = Course.Create(department.Id, null, "CS101", "Intro A", 10, null, world.DirectorA);
        var courseB = Course.Create(department.Id, null, "CS202", "Intro B", 10, null, world.DirectorB);
        db.Courses.AddRange(courseA, courseB);
        var offeringA = CourseOffering.Create(courseA.Id, world.DirectorA, "2025/26", "Term 1", new DateOnly(2025, 9, 1), new DateOnly(2026, 1, 31));
        var offeringB = CourseOffering.Create(courseB.Id, world.DirectorB, "2025/26", "Term 1", new DateOnly(2025, 9, 1), new DateOnly(2026, 1, 31));
        db.CourseOfferings.AddRange(offeringA, offeringB);
        await db.SaveChangesAsync();

        world.CourseA = courseA.Id;
        world.OfferingA = offeringA.Id;
        world.OfferingB = offeringB.Id;

        // The directors hold the matching course-scope CourseDirector rows (both checks must pass).
        await world.GrantCourseAsync(world.DirectorA, RoleNames.CourseDirector, world.OfferingA);
        await world.GrantCourseAsync(world.DirectorB, RoleNames.CourseDirector, world.OfferingB);
        return world;
    }

    /// <summary>Creates a user without a password (fine for service-level tests).</summary>
    public async Task<Guid> NewUserAsync(string email, bool active = true)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = User.Create(email, "Test Person", null, null);
        if (!active)
        {
            user.Deactivate();
        }

        var result = await users.CreateAsync(user);
        result.Succeeded.ShouldBeTrue(string.Join("; ", result.Errors.Select(e => e.Code)));
        return user.Id;
    }

    /// <summary>A user with a password, for tests that log in over HTTP.</summary>
    public async Task<Guid> NewLoginUserAsync(string email) =>
        await Auth.TestAccounts.CreateAsync(_factory, email);

    public async Task GrantGlobalAsync(Guid userId, string role, TimeSpan? validFromOffset = null, TimeSpan? validUntilOffset = null)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var roleId = await RoleIdAsync(scope, role);

        var row = UserRole.Global(userId, roleId, null, Now + (validFromOffset ?? TimeSpan.FromDays(-30)));
        if (validUntilOffset is not null)
        {
            row.Revoke(Now + validUntilOffset.Value);
        }

        db.UserRoles.Add(row);
        await db.SaveChangesAsync();
    }

    /// <summary>Gives a course-scope role. Offsets are relative to "now"; default window is "valid for a long time".</summary>
    public async Task GrantCourseAsync(
        Guid userId, string role, Guid offeringId, TimeSpan? validFromOffset = null, TimeSpan? validUntilOffset = null)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var roleId = await RoleIdAsync(scope, role);

        db.UserRoles.Add(UserRole.ForOffering(
            userId, roleId, offeringId, null,
            Now + (validFromOffset ?? TimeSpan.FromDays(-30)),
            validUntilOffset is null ? null : Now + validUntilOffset.Value));
        await db.SaveChangesAsync();
    }

    /// <summary>Enrols a student; <paramref name="status"/> other than Active is applied by moving the row afterwards.</summary>
    public async Task EnrolAsync(Guid studentId, Guid offeringId, EnrolmentStatus status = EnrolmentStatus.Active)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var enrolment = Enrolment.Enrol(studentId, offeringId, DirectorA, Now);
        if (status != EnrolmentStatus.Active)
        {
            enrolment.ChangeStatus(status);
        }

        db.Enrolments.Add(enrolment);
        await db.SaveChangesAsync();
    }

    public async Task DeactivateUserAsync(Guid userId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        user.Deactivate();
        await db.SaveChangesAsync();
    }

    public async Task SoftDeleteUserAsync(Guid userId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        user.MarkDeleted(Now);
        await db.SaveChangesAsync();
    }

    public async Task SoftDeleteCourseAsync(Guid courseId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var course = await db.Courses.SingleAsync(c => c.Id == courseId);
        course.MarkDeleted(Now);
        await db.SaveChangesAsync();
    }

    /// <summary>Ends a course role now through the domain method (what the staff-revoke endpoint will do).</summary>
    public async Task RevokeCourseRoleAsync(Guid userId, string role, Guid offeringId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var roleId = await RoleIdAsync(scope, role);
        var row = await db.UserRoles.SingleAsync(r => r.UserId == userId && r.RoleId == roleId && r.ScopeId == offeringId);
        row.Revoke(Now);
        await db.SaveChangesAsync();
    }

    private static async Task<Guid> RoleIdAsync(AsyncServiceScope scope, string role)
    {
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
        return (await roles.FindByNameAsync(role) ?? throw new InvalidOperationException($"Role {role} is not seeded.")).Id;
    }
}
