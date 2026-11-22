using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Infrastructure.Seed;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;
using SecureLearn.Web.IntegrationTests.Security;

namespace SecureLearn.Web.IntegrationTests.Seeding;

/// <summary>
/// The Development-only demo world (S12, <see cref="DemoDataSeeder"/>): one account per role plus one sample course, all from
/// the user-secret <c>Seeding:DemoPassword</c>. The test values below are made up for these tests and are not real secrets.
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class DemoDataSeederTests(TestDatabaseFixture database) : AuthTestBase(database)
{
    private const string BootstrapEmail = "root.admin@example.edu";
    private const string BootstrapPassword = "Giraffe-Lamp-Table-47!";
    private const string DemoPassword = "Walnut-Harbour-Sketch-92#";
    private const string NewPassword = "Copper-Meadow-Violin-58!";

    private static readonly string[] DemoEmails =
    [
        DemoDataSeeder.StudentEmail, DemoDataSeeder.TaEmail, DemoDataSeeder.LecturerEmail,
        DemoDataSeeder.DirectorEmail, DemoDataSeeder.StudentsAdminEmail,
    ];

    private string UploadRoot { get; } = Path.Combine(AppContext.BaseDirectory, "upload-tests", Guid.NewGuid().ToString("N"));

    protected override IDictionary<string, string?>? Settings => new Dictionary<string, string?>
    {
        ["Bootstrap:AdminEmail"] = BootstrapEmail,
        ["Bootstrap:AdminInitialPassword"] = BootstrapPassword,
        ["Seeding:DemoPassword"] = DemoPassword,
        ["Uploads:RootPath"] = UploadRoot,
    };

    public override Task DisposeAsync()
    {
        var task = base.DisposeAsync();
        try
        {
            if (Directory.Exists(UploadRoot))
            {
                Directory.Delete(UploadRoot, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best effort: a locked temp file must not fail a test run.
        }

        return task;
    }

    [DbFact]
    public async Task It_creates_one_account_per_role_and_a_staffed_sample_course_and_a_second_run_changes_nothing()
    {
        await SeedEverythingAsync();
        var first = await SnapshotAsync();

        var demoUsers = await QueryAsync(db => db.Users.AsNoTracking().Where(u => DemoEmails.Contains(u.Email!)).ToListAsync());
        demoUsers.Count.ShouldBe(5);
        foreach (var user in demoUsers)
        {
            user.IsActive.ShouldBeTrue(user.Email);
            user.MustChangePassword.ShouldBeTrue(user.Email);
            user.TempPasswordExpiresAt!.Value.ShouldBeInRange(Factory.Clock.UtcNow.AddHours(71), Factory.Clock.UtcNow.AddHours(73));
            user.PasswordHash.ShouldNotBeNullOrEmpty();
            user.PasswordHash.ShouldNotContain(DemoPassword);
        }

        // One account per role (global marker) and exactly ONE System Admin: the bootstrap account, no second one.
        var globalRoles = await QueryAsync(async db => await (
            from ur in db.UserRoles
            join r in db.Roles on ur.RoleId equals r.Id
            join u in db.Users on ur.UserId equals u.Id
            where ur.ScopeId == Guid.Empty
            select new { u.Email, Role = r.Name }).ToListAsync());
        globalRoles.Count(x => x.Role == RoleNames.SystemAdmin).ShouldBe(1);
        globalRoles.Single(x => x.Role == RoleNames.SystemAdmin).Email.ShouldBe(BootstrapEmail);
        globalRoles.Where(x => DemoEmails.Contains(x.Email!)).Select(x => (x.Email, x.Role)).Order().ShouldBe(
        [
            (DemoDataSeeder.DirectorEmail, RoleNames.CourseDirector),
            (DemoDataSeeder.LecturerEmail, RoleNames.Lecturer),
            (DemoDataSeeder.StudentEmail, RoleNames.Student),
            (DemoDataSeeder.StudentsAdminEmail, RoleNames.StudentsAdmin),
            (DemoDataSeeder.TaEmail, RoleNames.TA),
        ]);

        var ids = demoUsers.ToDictionary(u => u.Email!, u => u.Id, StringComparer.Ordinal);
        var course = await QueryAsync(db => db.Courses.AsNoTracking().SingleAsync());
        course.Code.ShouldBe(DemoDataSeeder.CourseCode);
        course.CreatedBy.ShouldBe(ids[DemoDataSeeder.DirectorEmail]);
        var offering = await QueryAsync(db => db.CourseOfferings.AsNoTracking().SingleAsync());
        offering.CourseId.ShouldBe(course.Id);
        offering.CourseDirectorId.ShouldBe(ids[DemoDataSeeder.DirectorEmail]);

        // Course-scope rows (D54): director, TA and Lecturer, each valid now and open-ended.
        var courseRows = await QueryAsync(async db => await (
            from ur in db.UserRoles
            join r in db.Roles on ur.RoleId equals r.Id
            where ur.ScopeId == offering.Id
            select new { ur.UserId, Role = r.Name, ur.ValidFrom, ur.ValidUntil, ur.AssignedBy }).ToListAsync());
        courseRows.Count.ShouldBe(3);
        courseRows.ShouldAllBe(r => r.ValidUntil == null && r.ValidFrom <= Factory.Clock.UtcNow);
        courseRows.Single(r => r.Role == RoleNames.CourseDirector).UserId.ShouldBe(ids[DemoDataSeeder.DirectorEmail]);
        courseRows.Single(r => r.Role == RoleNames.TA).UserId.ShouldBe(ids[DemoDataSeeder.TaEmail]);
        courseRows.Single(r => r.Role == RoleNames.Lecturer).UserId.ShouldBe(ids[DemoDataSeeder.LecturerEmail]);

        // The student is actively enrolled by the Students Admin and (D44) holds no staff row on the offering.
        var enrolment = await QueryAsync(db => db.Enrolments.AsNoTracking().SingleAsync());
        enrolment.StudentId.ShouldBe(ids[DemoDataSeeder.StudentEmail]);
        enrolment.Status.ShouldBe(EnrolmentStatus.Active);
        enrolment.EnrolledBy.ShouldBe(ids[DemoDataSeeder.StudentsAdminEmail]);
        courseRows.ShouldNotContain(r => r.UserId == enrolment.StudentId);

        var assignment = await QueryAsync(db => db.Assignments.AsNoTracking().SingleAsync());
        assignment.Title.ShouldBe(DemoDataSeeder.AssignmentTitle);
        assignment.CreatedBy.ShouldBe(ids[DemoDataSeeder.LecturerEmail]);
        assignment.DueAt.ShouldBeGreaterThan(Factory.Clock.UtcNow);
        var announcement = await QueryAsync(db => db.Announcements.AsNoTracking().SingleAsync());
        announcement.OfferingId.ShouldBe(offering.Id);
        announcement.AuthorId.ShouldBe(ids[DemoDataSeeder.LecturerEmail]);

        // The material is visible at once and its bytes really are in the storage, matching the stored hash.
        var material = await QueryAsync(db => db.CourseMaterials.AsNoTracking().SingleAsync());
        material.VisibleFrom.ShouldBeNull();
        material.UploadedBy.ShouldBe(ids[DemoDataSeeder.LecturerEmail]);
        material.ContentType.ShouldStartWith("text/plain");
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            await using var stored = await scope.ServiceProvider.GetRequiredService<IFileStorage>().OpenReadAsync(material.StorageKey, CancellationToken.None);
            stored.ShouldNotBeNull();
            using var buffer = new MemoryStream();
            await stored.CopyToAsync(buffer);
            buffer.Length.ShouldBe(material.SizeBytes);
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(buffer.ToArray())).ShouldBe(material.Sha256);
        }

        // Idempotent: a second and third run add nothing and change nothing.
        await SeedEverythingAsync();
        await SeedEverythingAsync();
        (await SnapshotAsync()).ShouldBe(first);
    }

    [DbFact]
    public async Task It_logs_no_password_and_a_second_run_does_not_reset_an_existing_demo_password()
    {
        await RunReferenceSeederAsync();
        var logger = new ListLogger();

        await RunDemoSeederAsync("Development", DemoPassword, logger);
        await RunDemoSeederAsync("Development", "Another-Secret-Value-2026#", logger); // a different secret later: existing accounts keep theirs

        logger.Messages.ShouldAllBe(m => !m.Contains(DemoPassword, StringComparison.Ordinal) && !m.Contains("Another-Secret", StringComparison.Ordinal));
        using var client = NewClient();
        (await client.LoginAsync(DemoDataSeeder.StudentEmail, DemoPassword)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await QueryAsync(db => db.AuditLogs.AsNoTracking().ToListAsync()))
            .ShouldAllBe(a => !(a.NewValues ?? string.Empty).Contains(DemoPassword, StringComparison.Ordinal));
    }

    [DbFact]
    public async Task Outside_Development_nothing_is_created()
    {
        await RunReferenceSeederAsync();
        foreach (var environment in new[] { "Production", "Staging", "Test" })
        {
            var logger = new ListLogger();
            await RunDemoSeederAsync(environment, DemoPassword, logger);

            (await QueryAsync(db => db.Users.CountAsync())).ShouldBe(0, environment);
            (await QueryAsync(db => db.Courses.CountAsync())).ShouldBe(0, environment);
            logger.Messages.ShouldAllBe(m => !m.Contains(DemoPassword, StringComparison.Ordinal));
        }

        StoredFiles().ShouldBeEmpty();
    }

    [DbFact]
    public async Task Without_the_secret_it_logs_a_warning_naming_the_setting_and_creates_nothing()
    {
        await RunReferenceSeederAsync();
        foreach (var missing in new string?[] { null, string.Empty })
        {
            var logger = new ListLogger();
            await RunDemoSeederAsync("Development", missing, logger);

            (await QueryAsync(db => db.Users.CountAsync())).ShouldBe(0);
            (await QueryAsync(db => db.Courses.CountAsync())).ShouldBe(0);
            logger.Messages.Single().ShouldContain("Seeding:DemoPassword");
            logger.Levels.Single().ShouldBe(LogLevel.Warning);
        }
    }

    [DbFact]
    public async Task A_password_that_breaks_the_rules_creates_nothing_and_only_the_rule_codes_are_logged()
    {
        await RunReferenceSeederAsync();
        var weakPasswords = new[] { "short", "alllowercaseletters", "Demo-Student-Password-2026!" /* contains the user data */ };
        foreach (var weak in weakPasswords)
        {
            var logger = new ListLogger();
            await RunDemoSeederAsync("Development", weak, logger);

            (await QueryAsync(db => db.Users.CountAsync())).ShouldBe(0, weak);
            (await QueryAsync(db => db.Courses.CountAsync())).ShouldBe(0, weak);
            var message = logger.Messages.Single();
            message.ShouldContain("Failed rules:");
            message.ShouldNotContain(weak, Case.Sensitive);
        }

        var contains = new ListLogger();
        await RunDemoSeederAsync("Development", weakPasswords[2], contains);
        contains.Messages.Single().ShouldContain("PasswordContainsUserData");
        var tooShort = new ListLogger();
        await RunDemoSeederAsync("Development", "short", tooShort);
        tooShort.Messages.Single().ShouldContain("PasswordTooShort");
    }

    [DbFact]
    public async Task Without_the_demo_department_it_warns_and_creates_nothing()
    {
        var logger = new ListLogger(); // the reference seeder was NOT run: no department "CS"

        await RunDemoSeederAsync("Development", DemoPassword, logger);

        (await QueryAsync(db => db.Users.CountAsync())).ShouldBe(0);
        logger.Messages.Single().ShouldContain("department");
    }

    [DbFact]
    public async Task The_demo_world_satisfies_the_whole_access_matrix_once_every_account_has_changed_its_password()
    {
        await SeedEverythingAsync();
        var offering = await QueryAsync(db => db.CourseOfferings.AsNoTracking().SingleAsync());
        var offeringOut = await CreateUnlinkedOfferingAsync();

        // The demo accounts start gated: a temporary password may only be changed (D62), nothing else works yet.
        using (var gated = NewClient())
        {
            (await gated.LoginAsync(DemoDataSeeder.StudentEmail, DemoPassword)).StatusCode.ShouldBe(HttpStatusCode.OK);
            using var blocked = await gated.GetAsync("/api/student/offerings");
            blocked.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await CodeAsync(blocked)).ShouldBe("password.change_required");
        }

        var logins = new Dictionary<string, (string Email, string InitialPassword)>
        {
            [RoleNames.Student] = (DemoDataSeeder.StudentEmail, DemoPassword),
            [RoleNames.TA] = (DemoDataSeeder.TaEmail, DemoPassword),
            [RoleNames.Lecturer] = (DemoDataSeeder.LecturerEmail, DemoPassword),
            [RoleNames.CourseDirector] = (DemoDataSeeder.DirectorEmail, DemoPassword),
            [RoleNames.StudentsAdmin] = (DemoDataSeeder.StudentsAdminEmail, DemoPassword),
            [RoleNames.SystemAdmin] = (BootstrapEmail, BootstrapPassword), // the bootstrap admin plays the System Admin
        };

        var clients = new Dictionary<string, ApiClient>();
        foreach (var (role, (email, initialPassword)) in logins)
        {
            var client = NewClient();
            (await client.LoginAsync(email, initialPassword)).StatusCode.ShouldBe(HttpStatusCode.OK, role);
            using var change = await client.PostAsync("/api/me/password", new { currentPassword = initialPassword, newPassword = NewPassword });
            change.StatusCode.ShouldBe(HttpStatusCode.NoContent, role);
            await client.FetchCsrfAsync();
            clients[role] = client;
        }

        async Task<ApiClient> LoginAsync(string role)
        {
            var client = NewClient();
            (await client.LoginAsync(logins[role].Email, NewPassword)).EnsureSuccessStatusCode();
            return client;
        }

        var anonymous = NewClient();
        await anonymous.FetchCsrfAsync();

        var result = await MatrixRunner.RunAsync(new MatrixWorld
        {
            Factory = Factory,
            OfferingIn = offering.Id,
            OfferingOut = offeringOut,
            Anonymous = anonymous,
            Clients = clients,
            FreshLoginAsync = LoginAsync,
        });

        result.Checks.ShouldBe(PrivilegeMatrix.ExpectedChecks);
        result.Failures.ShouldBeEmpty($"{result.Failures.Count} wrong cell(s):{Environment.NewLine}{string.Join(Environment.NewLine, result.Failures)}");

        // And the sample content is really reachable the way a tester would use it.
        (await ReadPagedCountAsync(clients[RoleNames.Student], $"/api/offerings/{offering.Id}/materials")).ShouldBe(1);
        (await ReadPagedCountAsync(clients[RoleNames.Student], $"/api/offerings/{offering.Id}/assignments")).ShouldBe(1);
        (await ReadPagedCountAsync(clients[RoleNames.Student], $"/api/offerings/{offering.Id}/announcements")).ShouldBe(1);
        (await ReadPagedCountAsync(clients[RoleNames.StudentsAdmin], $"/api/students-admin/offerings/{offering.Id}/enrolments")).ShouldBe(1);
        (await ReadPagedCountAsync(clients[RoleNames.TA], "/api/staff/offerings")).ShouldBe(1);
        (await ReadPagedCountAsync(clients[RoleNames.CourseDirector], "/api/director/offerings")).ShouldBe(1);
        var material = await QueryAsync(db => db.CourseMaterials.AsNoTracking().SingleAsync());
        using var download = await clients[RoleNames.Student].GetAsync($"/api/offerings/{offering.Id}/materials/{material.Id}/download");
        download.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await download.Content.ReadAsStringAsync()).ShouldContain("demo course");
    }

    // ---------- helpers ----------

    // The real startup sequence (roles, bootstrap admin, demo reference data, demo data), with the app's own configuration.
    private async Task SeedEverythingAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.SeedAsync();
    }

    private async Task RunReferenceSeederAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DemoReferenceDataSeeder>().SeedAsync(CancellationToken.None);
    }

    private async Task RunDemoSeederAsync(string environment, string? password, ListLogger logger)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Seeding:DemoPassword"] = password })
            .Build();
        var seeder = new DemoDataSeeder(
            sp.GetRequiredService<UserManager<User>>(),
            sp.GetRequiredService<RoleManager<Role>>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<IClock>(),
            configuration,
            new StubEnvironment(environment),
            sp.GetRequiredService<IFileStorage>(),
            logger);
        await seeder.SeedAsync(CancellationToken.None);
    }

    // Everything the seeder made, as comparable text (ids included), to prove a second run changes nothing.
    private async Task<string> SnapshotAsync()
    {
        var users = await QueryAsync(db => db.Users.AsNoTracking().OrderBy(u => u.Email).Select(u => u.Id + "|" + u.Email + "|" + u.PasswordHash).ToListAsync());
        var userRoles = await QueryAsync(db => db.UserRoles.AsNoTracking().OrderBy(r => r.UserId).ThenBy(r => r.RoleId).ThenBy(r => r.ScopeId)
            .Select(r => r.UserId + "|" + r.RoleId + "|" + r.ScopeId + "|" + r.ValidFrom.ToString("O") + "|" + r.ValidUntil).ToListAsync());
        var courses = await QueryAsync(db => db.Courses.IgnoreQueryFilters().AsNoTracking().Select(c => c.Id.ToString()).ToListAsync());
        var offerings = await QueryAsync(db => db.CourseOfferings.AsNoTracking().Select(o => o.Id.ToString()).ToListAsync());
        var enrolments = await QueryAsync(db => db.Enrolments.AsNoTracking().Select(e => e.Id.ToString()).ToListAsync());
        var assignments = await QueryAsync(db => db.Assignments.IgnoreQueryFilters().AsNoTracking().Select(a => a.Id.ToString()).ToListAsync());
        var materials = await QueryAsync(db => db.CourseMaterials.IgnoreQueryFilters().AsNoTracking().Select(m => m.Id + "|" + m.StorageKey).ToListAsync());
        var announcements = await QueryAsync(db => db.Announcements.IgnoreQueryFilters().AsNoTracking().Select(a => a.Id.ToString()).ToListAsync());
        return string.Join("\n", users.Concat(userRoles).Concat(courses).Concat(offerings).Concat(enrolments).Concat(assignments).Concat(materials).Concat(announcements))
            + "\nfiles:" + StoredFiles().Length;
    }

    private string[] StoredFiles() =>
        Directory.Exists(UploadRoot)
            ? [.. Directory.EnumerateFiles(UploadRoot, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(UploadRoot, f))
                .Where(f => !f.StartsWith(".staging", StringComparison.Ordinal))]
            : [];

    // A second offering run by another Course Director: nobody in the demo is linked to it (the "out of scope" side).
    private async Task<Guid> CreateUnlinkedOfferingAsync()
    {
        var directorId = await TestAccounts.CreateAsync(Factory, "director.two@example.edu", roles: RoleNames.CourseDirector);
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var departmentId = await db.Departments.Where(d => d.Code == DemoDataSeeder.DepartmentCode).Select(d => d.Id).SingleAsync();
        var directorRoleId = await db.Roles.Where(r => r.Name == RoleNames.CourseDirector).Select(r => r.Id).SingleAsync();

        var course = Course.Create(departmentId, null, "OTHER202", "Another course", 10, null, directorId);
        var offering = CourseOffering.Create(course.Id, directorId, "2026/27", "Term 1", new DateOnly(2026, 9, 1), new DateOnly(2027, 1, 31));
        db.Courses.Add(course);
        db.CourseOfferings.Add(offering);
        db.UserRoles.Add(UserRole.ForOffering(directorId, directorRoleId, offering.Id, directorId, Factory.Clock.UtcNow.AddDays(-1), null));
        await db.SaveChangesAsync();
        return offering.Id;
    }

    private static async Task<int> ReadPagedCountAsync(ApiClient client, string url)
    {
        using var response = await client.GetAsync(url);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, url);
        return (await ApiClient.ReadAsync(response)).GetProperty("items").GetArrayLength();
    }

    private static async Task<string> CodeAsync(HttpResponseMessage response) =>
        (await ApiClient.ReadAsync(response)).GetProperty("code").GetString()!;

    private sealed class StubEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "Tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class ListLogger : ILogger<DemoDataSeeder>
    {
        public List<string> Messages { get; } = [];

        public List<LogLevel> Levels { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Levels.Add(logLevel);
            Messages.Add(formatter(state, exception));
        }
    }
}
