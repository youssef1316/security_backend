namespace SecureLearn.Web.IntegrationTests.Database;

/// <summary>
/// Every test class that touches the database joins this collection. xUnit runs the classes of one collection one
/// after another and shares ONE <see cref="TestDatabaseFixture"/>, so two classes can never migrate the
/// database at the same time. The tables are never emptied: the tests add data to the configured database and are not isolated.
/// </summary>
[CollectionDefinition(Name)]
public sealed class DatabaseTestGroup : ICollectionFixture<TestDatabaseFixture>
{
    public const string Name = "Database";
}
