using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using SecureLearn.Application.Abstractions;
using SecureLearn.Infrastructure.Persistence.Interceptors;
using SecureLearn.Infrastructure.Time;

namespace SecureLearn.Infrastructure.Persistence;

/// <summary>
/// Used ONLY by the <c>dotnet ef</c> command line tool (migrations). It connects as the schema owner
/// (<c>lms_owner</c>) using <c>ConnectionStrings:Owner</c> from user-secrets or an environment variable
/// (<c>ConnectionStrings__Owner</c>). The app itself never uses this class or the owner account.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    // Same id as the Web project's UserSecretsId, so one "dotnet user-secrets set" on Web serves both.
    private const string WebUserSecretsId = "securelearn-web-dev";

    public AppDbContext CreateDbContext(string[] args)
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets(WebUserSecretsId)
            .AddEnvironmentVariables()
            .Build();

        var owner = configuration.GetConnectionString("Owner");
        if (string.IsNullOrWhiteSpace(owner))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:Owner is not set. Set it with: dotnet user-secrets set \"ConnectionStrings:Owner\" \"<lms_owner connection string>\" " +
                "--project src/SecureLearn.Web  (or set the ConnectionStrings__Owner environment variable).");
        }

        var clock = new SystemClock();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(owner, npgsql => npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(new SoftDeleteInterceptor(clock), new TimestampInterceptor(clock))
            .Options;

        return new AppDbContext(options);
    }
}
