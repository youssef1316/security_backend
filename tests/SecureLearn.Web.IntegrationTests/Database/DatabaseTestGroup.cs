namespace SecureLearn.Web.IntegrationTests.Database;

/// <summary>
/// Every test class that touches the database joins this collection. xUnit runs the classes of one collection one
/// after another and shares ONE <see cref="TestDatabaseFixture"/>, so two classes can never migrate or empty the
/// database at the same time. Each test then starts by emptying the tables (see <c>AuthTestBase</c>).
/// </summary>
[CollectionDefinition(Name)]
public sealed class DatabaseTestGroup : ICollectionFixture<TestDatabaseFixture>
{
    public const string Name = "Database";
}
