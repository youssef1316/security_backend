using Microsoft.EntityFrameworkCore;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Web.IntegrationTests.Database;

/// <summary>
/// Prepares the configured database once per test class: applies the migrations as the owner account.
/// It does not empty any table (decision of 2026-11-29): tests write into the configured database and are not isolated.
/// Does nothing when the secrets are missing (the [DbFact] tests are skipped in that case).
/// </summary>
public sealed class TestDatabaseFixture : IAsyncLifetime
{
    /// <summary>The lms_app connection string the app under test should use (ConnectionStrings:Default).</summary>
    public string AppConnectionString => TestDatabaseSettings.App
        ?? throw new InvalidOperationException(TestDatabaseSettings.SkipMessage);

    private static string OwnerConnectionString => TestDatabaseSettings.Owner
        ?? throw new InvalidOperationException(TestDatabaseSettings.SkipMessage);

    public async Task InitializeAsync()
    {
        if (!TestDatabaseSettings.IsConfigured)
        {
            return;
        }

        TestDatabaseSettings.EnsureTargetsTestDatabase(OwnerConnectionString, "TestOwner");
        TestDatabaseSettings.EnsureTargetsTestDatabase(AppConnectionString, "TestApp");

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(OwnerConnectionString, npgsql => npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .UseSnakeCaseNamingConvention()
            .Options;
        await using (var context = new AppDbContext(options))
        {
            await context.Database.MigrateAsync();
        }

    }

    public Task DisposeAsync() => Task.CompletedTask;
}
