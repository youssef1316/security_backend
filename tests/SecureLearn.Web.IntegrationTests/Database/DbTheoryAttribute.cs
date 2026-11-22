namespace SecureLearn.Web.IntegrationTests.Database;

/// <summary>[Theory] counterpart of <see cref="DbFactAttribute"/>: skipped with a clear message without the database secrets.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class DbTheoryAttribute : TheoryAttribute
{
    public DbTheoryAttribute()
    {
        if (!TestDatabaseSettings.IsConfigured)
        {
            Skip = TestDatabaseSettings.SkipMessage;
        }
    }
}
