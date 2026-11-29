using FluentValidation;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace SecureLearn.Web.IntegrationTests.Infrastructure;

/// <summary>
/// Starts the real app in memory. No database is needed: the DbContext is only built when something asks for it.
/// Logs and Data Protection keys go to a throw-away temp folder so tests never write into the source tree.
/// </summary>
public class AppFactory : WebApplicationFactory<Program>
{
    private readonly string _environment;
    private readonly Dictionary<string, string?> _settings;
    private readonly string _tempDirectory = Path.Combine(Path.GetTempPath(), "securelearn-web-tests", Guid.NewGuid().ToString("N"));

    public AppFactory(string environment, IDictionary<string, string?>? settings = null)
    {
        _environment = environment;
        _settings = new Dictionary<string, string?>
        {
            ["Serilog:WriteTo:1:Args:path"] = Path.Combine(_tempDirectory, "logs", "lms-.json"),
            ["DataProtection:KeysPath"] = Path.Combine(_tempDirectory, "keys"),
            // Never seed from a test host: Development turns seeding on, and the DB-less tests must not touch a database.
            ["Seeding:RunAtStartup"] = "false",
            // The daily completion job must never run behind a test's back (tests call the completion service themselves).
            ["Completion:RunDaily"] = "false",
        };
        if (settings is not null)
        {
            foreach (var pair in settings)
            {
                _settings[pair.Key] = pair.Value;
            }
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEnvironment(_environment);
        // UseSetting puts the values into the HOST configuration, which Program.cs can already see while it is
        // still building the app (ConfigureAppConfiguration would only apply after Program.cs read its settings).
        foreach (var pair in _settings)
        {
            builder.UseSetting(pair.Key, pair.Value);
        }

        builder.ConfigureServices(services =>
        {
            // Test-only endpoints (see TestOnlyController) and the validator they use.
            services.AddControllers().AddApplicationPart(typeof(TestOnlyController).Assembly);
            services.AddScoped<IValidator<TestRequest>, TestRequestValidator>();
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            try
            {
                if (Directory.Exists(_tempDirectory))
                {
                    Directory.Delete(_tempDirectory, recursive: true);
                }
            }
            catch (IOException)
            {
                // Best effort: a locked temp file must not fail a test run.
            }
        }
    }
}

/// <summary>The default Development app. xUnit class fixtures need a type with exactly one public constructor.</summary>
public sealed class DevelopmentAppFactory() : AppFactory("Development");
