using Microsoft.EntityFrameworkCore;
using Npgsql;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Web.IntegrationTests.Database;

/// <summary>
/// Prepares the local <c>lms_test</c> database once per test class: applies the migrations as the owner account,
/// then empties every table. Call <see cref="ResetAsync"/> to start a test from a clean database.
/// Does nothing when the secrets are missing (the [DbFact] tests are skipped in that case).
/// </summary>
public sealed class TestDatabaseFixture : IAsyncLifetime
{
    // The table names come from the database catalogue and are quoted by the server (%I), never built from input.
    private const string TruncateAllSql = """
        DO $$
        DECLARE tables text;
        BEGIN
            SELECT string_agg(format('%I.%I', schemaname, tablename), ', ') INTO tables
            FROM pg_tables
            WHERE schemaname = 'public' AND tablename <> '__EFMigrationsHistory';
            IF tables IS NOT NULL THEN
                EXECUTE 'TRUNCATE TABLE ' || tables || ' RESTART IDENTITY CASCADE';
            END IF;
        END $$;
        """;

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

        await ResetAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>Empties every table (as the owner account) and restarts identity counters.</summary>
    public async Task ResetAsync()
    {
        TestDatabaseSettings.EnsureTargetsTestDatabase(OwnerConnectionString, "TestOwner");

        await using var connection = new NpgsqlConnection(OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(TruncateAllSql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
