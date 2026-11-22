namespace SecureLearn.Web.IntegrationTests.Database;

/// <summary>
/// Like [Fact], but skipped with a clear message when the test-database secrets are not configured,
/// so a fresh checkout still has a green <c>dotnet test</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class DbFactAttribute : FactAttribute
{
    public DbFactAttribute()
    {
        if (!TestDatabaseSettings.IsConfigured)
        {
            Skip = TestDatabaseSettings.SkipMessage;
        }
    }
}
