using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace SecureLearn.Infrastructure.Seed;

public static class SeedingExtensions
{
    /// <summary>
    /// Seeds the six roles, the bootstrap admin and (Development only) demo departments/programmes at startup. The demo accounts and sample course are created only when <c>Seeding:DemoAccounts</c> is also true (D108, default false). Does nothing unless <c>Seeding:RunAtStartup</c> is true
    /// (off in appsettings.json, on in appsettings.Development.json, forced off by the test host) and a
    /// <c>ConnectionStrings:Default</c> exists, so tests and tools that start the app without a database never connect.
    /// </summary>
    public static async Task SeedDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(services);

        var configuration = services.GetRequiredService<IConfiguration>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Seeding");
        if (!configuration.GetValue<bool>("Seeding:RunAtStartup"))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("Default")))
        {
            logger.LogWarning("Seeding:RunAtStartup is on but ConnectionStrings:Default is not set; skipping seeding.");
            return;
        }

        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.SeedAsync(cancellationToken);
    }

    /// <summary>
    /// Runs the seeders now (roles first, then the bootstrap admin, then the Development-only demo departments and
    /// programmes, then the demo accounts and sample course; the demo seeders skip themselves in any other environment, and the
    /// demo accounts also skip themselves unless <c>Seeding:DemoAccounts</c> is true; the reference data always runs because the app has no API to create departments). Idempotent. Used by startup and by the tests.
    /// </summary>
    internal static async Task SeedAsync(this IServiceProvider scopedServices, CancellationToken cancellationToken = default)
    {
        await scopedServices.GetRequiredService<RoleSeeder>().SeedAsync();
        await scopedServices.GetRequiredService<BootstrapAdminSeeder>().SeedAsync(cancellationToken);
        await scopedServices.GetRequiredService<DemoReferenceDataSeeder>().SeedAsync(cancellationToken);
        await scopedServices.GetRequiredService<DemoDataSeeder>().SeedAsync(cancellationToken);
    }
}
