using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SecureLearn.Application.Abstractions;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Infrastructure;

/// <summary>
/// The app wired to the test database as the restricted <c>lms_app</c> account (like production), with a movable
/// clock and rate limits so high that ordinary tests never hit them. A test that wants a 429 passes tiny limits.
/// </summary>
public sealed class DbAppFactory : AppFactory
{
    public DbAppFactory(TestDatabaseFixture database, IDictionary<string, string?>? settings = null, string environment = "Development")
        : base(environment, Merge(database, settings))
    {
    }

    public FakeClock Clock { get; } = new();

    /// <summary>Everything the app logs while this factory runs (for "this secret is never logged" tests).</summary>
    public CapturingLogSink Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            // Test-only: cheap password hashing keeps the many logins fast. Production keeps the default iteration count.
            services.Configure<PasswordHasherOptions>(o => o.IterationCount = 1000);
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);
            services.AddSingleton<Serilog.Core.ILogEventSink>(Logs);
        });
    }

    private static Dictionary<string, string?> Merge(TestDatabaseFixture database, IDictionary<string, string?>? extra)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = database.AppConnectionString,
            ["RateLimiting:Global:PermitLimit"] = "100000",
            ["RateLimiting:Login:PermitLimit"] = "100000",
            ["RateLimiting:Password:PermitLimit"] = "100000",
            ["RateLimiting:Upload:PermitLimit"] = "100000",
        };
        if (extra is not null)
        {
            foreach (var pair in extra)
            {
                settings[pair.Key] = pair.Value;
            }
        }

        return settings;
    }
}
