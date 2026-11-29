using Microsoft.Extensions.Configuration;
using Npgsql;

namespace SecureLearn.Web.IntegrationTests.Database;

/// <summary>
/// Where the database-backed tests find their connection strings: this test project's own user-secrets
/// (<c>ConnectionStrings:TestOwner</c> and <c>ConnectionStrings:TestApp</c>) or the matching environment variables
/// (<c>ConnectionStrings__TestOwner</c>). Nothing is stored in the repository.
/// </summary>
public static class TestDatabaseSettings
{
    /// <summary>The default (and recommended) database the tests are allowed to write into.</summary>
    public const string DefaultDatabaseName = "lms_test";

    private static readonly Lazy<IConfigurationRoot> Configuration = new(() => new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("testsettings.json", optional: true)
        .AddUserSecrets(typeof(TestDatabaseSettings).Assembly, optional: true)
        .AddEnvironmentVariables()
        .Build());

    public const string SkipMessage =
        "Database tests skipped: set ConnectionStrings:TestOwner and ConnectionStrings:TestApp in this project's user-secrets " +
        "(dotnet user-secrets set ... --project tests/SecureLearn.Web.IntegrationTests). See docs/FILE_GUIDE.md.";

    public static string? Owner => Configuration.Value.GetConnectionString("TestOwner");

    public static string? App => Configuration.Value.GetConnectionString("TestApp");

    public static bool IsConfigured => !string.IsNullOrWhiteSpace(Owner) && !string.IsNullOrWhiteSpace(App);

    /// <summary>
    /// The one database the tests may write into. Defaults to <c>lms_test</c>; overridden by <c>TestDatabase:Name</c>
    /// in <c>testsettings.json</c> (currently <c>lms</c>, see design decision D25 - the tests write test data into it and never empty it).
    /// </summary>
    public static string RequiredDatabaseName
    {
        get
        {
            var name = Configuration.Value["TestDatabase:Name"];
            return string.IsNullOrWhiteSpace(name) ? DefaultDatabaseName : name;
        }
    }

    /// <summary>
    /// Refuses any connection string that does not point at <see cref="RequiredDatabaseName"/>, so a copy-paste
    /// mistake can never make the tests write into another database. Throws (the test fails loudly) instead of skipping.
    /// </summary>
    public static void EnsureTargetsTestDatabase(string connectionString, string settingName)
    {
        var database = new NpgsqlConnectionStringBuilder(connectionString).Database;
        if (!string.Equals(database, RequiredDatabaseName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"ConnectionStrings:{settingName} must use Database={RequiredDatabaseName} (the tests write into that database).");
        }
    }
}
