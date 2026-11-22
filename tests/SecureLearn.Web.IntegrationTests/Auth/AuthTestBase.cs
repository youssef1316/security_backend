using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Database;
using SecureLearn.Web.IntegrationTests.Infrastructure;

namespace SecureLearn.Web.IntegrationTests.Auth;

/// <summary>
/// Gives every test a clean database, seeded roles and its own app instance (so rate-limit counters and the fake
/// clock never leak between tests). Classes using it must carry <c>[Collection(DatabaseTestGroup.Name)]</c>.
/// </summary>
public abstract class AuthTestBase(TestDatabaseFixture database) : IAsyncLifetime
{
    protected TestDatabaseFixture Database { get; } = database;

    protected DbAppFactory Factory { get; private set; } = null!;

    /// <summary>Override to start the app with extra settings (for example a tiny rate limit).</summary>
    protected virtual IDictionary<string, string?>? Settings => null;

    public virtual async Task InitializeAsync()
    {
        await Database.ResetAsync();
        Factory = new DbAppFactory(Database, Settings);
        await TestAccounts.SeedRolesAsync(Factory);
    }

    public virtual Task DisposeAsync()
    {
        Factory.Dispose();
        return Task.CompletedTask;
    }

    protected ApiClient NewClient() => new(Factory);

    /// <summary>Runs a read against the database as the app account (new scope each call).</summary>
    protected async Task<T> QueryAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}
