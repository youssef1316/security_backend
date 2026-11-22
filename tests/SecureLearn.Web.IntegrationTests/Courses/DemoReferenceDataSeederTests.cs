using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Infrastructure.Seed;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;
using SecureLearn.Web.IntegrationTests.Infrastructure;

namespace SecureLearn.Web.IntegrationTests.Courses;

/// <summary>The Development-only demo departments and programmes (D56).</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class DemoReferenceDataSeederTests(TestDatabaseFixture database) : AuthTestBase(database)
{
    private async Task RunAsync(string environment, ILogger<DemoReferenceDataSeeder>? logger = null)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var seeder = new DemoReferenceDataSeeder(
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<IClock>(),
            new StubEnvironment(environment),
            logger ?? new ListLogger());
        await seeder.SeedAsync(CancellationToken.None);
    }

    [DbFact]
    public async Task It_creates_a_few_departments_and_programmes_that_belong_together_and_logs_the_ids()
    {
        var logger = new ListLogger();

        await RunAsync("Development", logger);

        var departments = await QueryAsync(db => db.Departments.AsNoTracking().ToListAsync());
        var programmes = await QueryAsync(db => db.Programmes.AsNoTracking().ToListAsync());
        departments.Select(d => d.Code).Order().ShouldBe(["BUS", "CS", "EE"]);
        programmes.Count.ShouldBe(4);
        programmes.ShouldAllBe(p => departments.Any(d => d.Id == p.DepartmentId));
        logger.Messages.Count(m => m.StartsWith("Demo department", StringComparison.Ordinal)).ShouldBe(3);
        logger.Messages.Count(m => m.StartsWith("Demo programme", StringComparison.Ordinal)).ShouldBe(4);
        logger.Messages.ShouldContain(m => m.Contains(departments.Single(d => d.Code == "CS").Id.ToString(), StringComparison.Ordinal));
    }

    [DbFact]
    public async Task Running_it_again_changes_nothing()
    {
        await RunAsync("Development");
        var firstIds = (await QueryAsync(db => db.Departments.AsNoTracking().Select(d => d.Id).ToListAsync())).Order().ToList();

        await RunAsync("Development");
        await RunAsync("Development");

        (await QueryAsync(db => db.Departments.CountAsync())).ShouldBe(3);
        (await QueryAsync(db => db.Programmes.CountAsync())).ShouldBe(4);
        (await QueryAsync(db => db.Departments.AsNoTracking().Select(d => d.Id).ToListAsync())).Order().ShouldBe(firstIds);
    }

    [DbTheory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Testing")]
    public async Task Outside_Development_it_creates_nothing(string environment)
    {
        await RunAsync(environment);

        (await QueryAsync(db => db.Departments.CountAsync())).ShouldBe(0);
        (await QueryAsync(db => db.Programmes.CountAsync())).ShouldBe(0);
    }

    [DbFact]
    public async Task A_row_that_already_exists_even_a_soft_deleted_one_is_never_created_a_second_time()
    {
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var department = Department.Create("CS", "Custom Computer Science", "Custom Faculty", Factory.Clock.UtcNow);
            department.MarkDeleted(Factory.Clock.UtcNow);
            db.Departments.Add(department);
            await db.SaveChangesAsync();
        }

        await RunAsync("Development");

        (await QueryAsync(db => db.Departments.IgnoreQueryFilters().CountAsync(d => d.Code == "CS"))).ShouldBe(1);
        (await QueryAsync(db => db.Departments.IgnoreQueryFilters().SingleAsync(d => d.Code == "CS"))).Name.ShouldBe("Custom Computer Science");
        (await QueryAsync(db => db.Programmes.CountAsync())).ShouldBe(4); // programmes attach to the existing row
    }

    [DbFact]
    public async Task At_startup_it_runs_only_when_seeding_is_on_and_the_environment_is_Development()
    {
        await Database.ResetAsync();

        using (var off = new DbAppFactory(Database, new Dictionary<string, string?> { ["Seeding:RunAtStartup"] = "false" }))
        using (off.CreateClient())
        {
        }

        (await QueryAsync(db => db.Departments.CountAsync())).ShouldBe(0);

        using (var production = new DbAppFactory(Database, new Dictionary<string, string?> { ["Seeding:RunAtStartup"] = "true" }, "Production"))
        using (production.CreateClient())
        {
        }

        (await QueryAsync(db => db.Departments.CountAsync())).ShouldBe(0);
        (await QueryAsync(db => db.Roles.CountAsync())).ShouldBe(6); // the roles seeder is not Development-only

        using (var development = new DbAppFactory(Database, new Dictionary<string, string?> { ["Seeding:RunAtStartup"] = "true" }))
        using (development.CreateClient())
        {
        }

        (await QueryAsync(db => db.Departments.CountAsync())).ShouldBe(3);
        (await QueryAsync(db => db.Programmes.CountAsync())).ShouldBe(4);
    }

    private sealed class StubEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "Tests";

        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class ListLogger : ILogger<DemoReferenceDataSeeder>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
