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
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Infrastructure.Seed;
using SecureLearn.Web.IntegrationTests.Database;
using SecureLearn.Web.IntegrationTests.Infrastructure;

namespace SecureLearn.Web.IntegrationTests.Auth;

[Collection(DatabaseTestGroup.Name)]
public sealed class SeederTests(TestDatabaseFixture database) : AuthTestBase(database)
{
    private const string AdminEmail = "root.admin@example.edu";

    // Test-only value (never a real secret). Passes the policy and contains no part of the admin's email or name.
    private const string InitialPassword = "Giraffe-Lamp-Table-47!";

    protected override IDictionary<string, string?>? Settings => new Dictionary<string, string?>
    {
        ["Bootstrap:AdminEmail"] = AdminEmail,
        ["Bootstrap:AdminInitialPassword"] = InitialPassword,
    };

    [DbFact]
    public async Task Role_seeder_creates_the_six_roles_once_with_the_privileged_flag()
    {
        await RunRoleSeederAsync(); // InitializeAsync already ran it once; running it again must change nothing
        await RunRoleSeederAsync();

        var roles = await QueryAsync(db => db.Roles.OrderBy(r => r.Name).ToListAsync());
        roles.Select(r => r.Name).ShouldBe(RoleNames.All.OrderBy(n => n, StringComparer.Ordinal).ToList());
        roles.Single(r => r.Name == RoleNames.Student).IsPrivileged.ShouldBeFalse();
        roles.Single(r => r.Name == RoleNames.TA).IsPrivileged.ShouldBeFalse();
        foreach (var name in RoleNames.Privileged)
        {
            roles.Single(r => r.Name == name).IsPrivileged.ShouldBeTrue(name);
        }
    }

    [DbFact]
    public async Task Bootstrap_admin_is_created_once_with_the_initial_password_flagged_temporary_and_holds_the_SystemAdmin_role()
    {
        var first = new ListLogger<BootstrapAdminSeeder>();
        await RunBootstrapAsync(first, "Development");
        var second = new ListLogger<BootstrapAdminSeeder>();
        await RunBootstrapAsync(second, "Development");

        var users = await QueryAsync(db => db.Users.ToListAsync());
        var admin = users.Single();
        admin.Email.ShouldBe(AdminEmail);
        admin.PasswordHash.ShouldNotBeNullOrEmpty();
        admin.PasswordHash.ShouldNotContain(InitialPassword);
        admin.IsActive.ShouldBeTrue();
        admin.MustChangePassword.ShouldBeTrue();
        admin.TempPasswordExpiresAt.ShouldNotBeNull();
        admin.TempPasswordExpiresAt!.Value.ShouldBeInRange(Factory.Clock.UtcNow.AddHours(71), Factory.Clock.UtcNow.AddHours(73));
        var admins = await QueryAsync(async db =>
            await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where r.Name == RoleNames.SystemAdmin select ur).ToListAsync());
        admins.Single().UserId.ShouldBe(admin.Id);
        admins[0].AssignedBy.ShouldBeNull();
        second.Messages.ShouldBeEmpty(); // nothing happened the second time
        first.Messages.ShouldAllBe(m => !m.Contains(InitialPassword, StringComparison.Ordinal)); // never logged
        (await QueryAsync(db => db.AuditLogs.AsNoTracking().ToListAsync()))
            .ShouldAllBe(a => !(a.NewValues ?? "").Contains(InitialPassword, StringComparison.Ordinal));
    }

    [DbFact]
    public async Task The_bootstrap_admin_logs_in_with_the_initial_password_must_change_it_and_can_then_work()
    {
        await RunBootstrapAsync(new ListLogger<BootstrapAdminSeeder>(), "Development");

        using var client = NewClient();
        var login = await client.LoginAsync(AdminEmail, InitialPassword);
        login.StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
        (await ApiClient.ReadAsync(login)).GetProperty("user").GetProperty("mustChangePassword").GetBoolean().ShouldBeTrue();
        (await client.GetAsync("/api/admin/users")).StatusCode.ShouldBe(System.Net.HttpStatusCode.Forbidden); // gated until changed

        (await client.PostAsync("/api/me/password", new { currentPassword = InitialPassword, newPassword = TestAccounts.OtherStrongPassword }))
            .StatusCode.ShouldBe(System.Net.HttpStatusCode.NoContent);

        (await client.GetAsync("/api/admin/users")).StatusCode.ShouldBe(System.Net.HttpStatusCode.OK);
        var me = await ApiClient.ReadAsync(await client.GetAsync("/api/me"));
        me.GetProperty("mustChangePassword").GetBoolean().ShouldBeFalse();
        me.GetProperty("roles")[0].GetProperty("role").GetString().ShouldBe(RoleNames.SystemAdmin);
    }

    [DbFact]
    public async Task Outside_Development_nothing_is_created_and_a_warning_says_bootstrap_is_Development_only()
    {
        foreach (var environment in new[] { "Production", "Staging", "Test" })
        {
            var logger = new ListLogger<BootstrapAdminSeeder>();
            await RunBootstrapAsync(logger, environment);

            (await QueryAsync(db => db.Users.CountAsync())).ShouldBe(0, environment);
            logger.Messages.Single().ShouldContain("Development-only");
            logger.Messages.ShouldAllBe(m => !m.Contains(InitialPassword, StringComparison.Ordinal));
        }
    }

    [DbFact]
    public async Task Nothing_is_created_when_a_System_Admin_already_exists_or_a_setting_is_missing()
    {
        await TestAccounts.CreateAsync(Factory, "existing.admin@example.edu", roles: RoleNames.SystemAdmin);
        await RunBootstrapAsync(new ListLogger<BootstrapAdminSeeder>(), "Development");
        (await QueryAsync(db => db.Users.CountAsync())).ShouldBe(1);

        await Database.ResetAsync();
        await TestAccounts.SeedRolesAsync(Factory);
        var noEmail = new ListLogger<BootstrapAdminSeeder>();
        var noPassword = new ListLogger<BootstrapAdminSeeder>();
        await RunBootstrapAsync(noEmail, "Development", email: "");
        await RunBootstrapAsync(noPassword, "Development", password: null);

        (await QueryAsync(db => db.Users.CountAsync())).ShouldBe(0);
        noEmail.Messages.Single().ShouldContain("not set");
        noPassword.Messages.Single().ShouldContain("not set");
    }

    [DbTheory]
    [InlineData("Short1!", "PasswordTooShort")]
    [InlineData("alllowercaselongenough1!", "PasswordRequiresUpper")]
    [InlineData("NoDigitsOrSymbolsHere", "PasswordRequiresDigit")]
    [InlineData("xx-root.admin@example.edu-91A!", "PasswordContainsUserData")] // contains the admin's own email
    [InlineData("MyPassword-Is-Great-9!", "PasswordTooCommon")]
    public async Task A_weak_initial_password_creates_nothing_and_the_warning_names_the_rule_but_never_the_value(string weak, string ruleCode)
    {
        var logger = new ListLogger<BootstrapAdminSeeder>();
        await RunBootstrapAsync(logger, "Development", password: weak);

        (await QueryAsync(db => db.Users.CountAsync())).ShouldBe(0);
        var warning = logger.Messages.Single();
        warning.ShouldContain(ruleCode);
        warning.ShouldNotContain(weak);
        (await QueryAsync(db => db.AuditLogs.CountAsync())).ShouldBe(0);
    }

    [DbFact]
    public async Task Startup_seeding_runs_only_when_switched_on()
    {
        await Database.ResetAsync(); // no roles now
        using var off = new DbAppFactory(Database, new Dictionary<string, string?> { ["Seeding:RunAtStartup"] = "false" });
        using (off.CreateClient())
        {
        }

        (await QueryAsync(db => db.Roles.CountAsync())).ShouldBe(0);

        using var on = new DbAppFactory(Database, new Dictionary<string, string?>
        {
            ["Seeding:RunAtStartup"] = "true",
            ["Bootstrap:AdminEmail"] = AdminEmail,
            ["Bootstrap:AdminInitialPassword"] = InitialPassword,
        });
        using (on.CreateClient())
        {
        }

        (await QueryAsync(db => db.Roles.CountAsync())).ShouldBe(6);
        (await QueryAsync(db => db.Users.CountAsync(u => u.Email == AdminEmail))).ShouldBe(1);
    }

    private async Task RunRoleSeederAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<RoleSeeder>().SeedAsync();
    }

    // Builds the seeder by hand so the test can pick the environment and capture what it logs.
    private async Task RunBootstrapAsync(
        ILogger<BootstrapAdminSeeder> logger, string environment, string? email = AdminEmail, string? password = InitialPassword)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Bootstrap:AdminEmail"] = email,
                ["Bootstrap:AdminInitialPassword"] = password,
            })
            .Build();
        var seeder = new BootstrapAdminSeeder(
            sp.GetRequiredService<UserManager<User>>(),
            sp.GetRequiredService<RoleManager<Role>>(),
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<IClock>(),
            configuration,
            new StubEnvironment(environment),
            logger);
        await seeder.SeedAsync(CancellationToken.None);
    }

    private sealed class StubEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "Tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
