using Npgsql;

namespace SecureLearn.Web.IntegrationTests.Database;

// Proves the lms_test set-up works. Skipped (with a message) until the test-project secrets are set.
[Collection(DatabaseTestGroup.Name)]
public sealed class TestDatabaseSmokeTests(TestDatabaseFixture database)
{
    [DbFact]
    public async Task Reset_leaves_the_tables_empty_and_the_app_account_can_read_them()
    {
        await database.ResetAsync();

        await using var connection = new NpgsqlConnection(database.AppConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT count(*) FROM users", connection);
        var count = (long)(await command.ExecuteScalarAsync())!;

        count.ShouldBe(0);
    }
}
