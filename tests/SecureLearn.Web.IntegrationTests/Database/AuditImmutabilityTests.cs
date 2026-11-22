using Npgsql;

namespace SecureLearn.Web.IntegrationTests.Database;

/// <summary>
/// The log tables are append-only FOR THE APP, enforced by the database and not by code: the runtime account <c>lms_app</c> (the
/// <c>TestApp</c> connection string, the same account the API uses) may SELECT and INSERT into <c>audit_logs</c> and
/// <c>login_attempts</c> but every UPDATE, DELETE and TRUNCATE is refused with SQLSTATE 42501 (insufficient privilege), see the
/// <c>Grants</c> migration. The rows are checked afterwards as the owner account, so "refused" really means "nothing changed".
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class AuditImmutabilityTests(TestDatabaseFixture database)
{
    private const string InsufficientPrivilege = "42501";

    // Plain constants, no input: the table and column names are fixed text in this file.
    private static readonly (string Table, string Insert, string Update, string Delete, string Truncate)[] Tables =
    [
        (
            "audit_logs",
            "INSERT INTO audit_logs (occurred_at, action) VALUES (now(), 'immutability.test')",
            "UPDATE audit_logs SET action = 'tampered'",
            "DELETE FROM audit_logs",
            "TRUNCATE TABLE audit_logs"
        ),
        (
            "login_attempts",
            "INSERT INTO login_attempts (normalized_email, ip_address, succeeded, attempted_at) VALUES ('IMMUTABILITY@TEST.LOCAL', '127.0.0.1', false, now())",
            "UPDATE login_attempts SET succeeded = true",
            "DELETE FROM login_attempts",
            "TRUNCATE TABLE login_attempts"
        ),
    ];

    [DbFact]
    public async Task The_app_account_can_insert_but_never_update_delete_or_truncate_the_log_tables()
    {
        await database.ResetAsync();

        foreach (var (table, insert, update, delete, truncate) in Tables)
        {
            // INSERT still works (the app must be able to write its trail).
            await using (var app = await OpenAsync(database.AppConnectionString))
            {
                await ExecuteAsync(app, insert);
                (await CountAsync(app, table)).ShouldBe(1, $"{table}: the app can read what it inserted");
            }

            foreach (var (verb, statement) in new[] { ("UPDATE", update), ("DELETE", delete), ("TRUNCATE", truncate) })
            {
                await using var app = await OpenAsync(database.AppConnectionString);
                var error = await Should.ThrowAsync<PostgresException>(() => ExecuteAsync(app, statement), $"{table}: {verb}");
                error.SqlState.ShouldBe(InsufficientPrivilege, $"{table}: {verb} must be a permission error, was: {error.SqlState}");
            }

            // Nothing changed: checked as the owner (who can read everything), not as the app.
            await using var owner = await OpenAsync(TestDatabaseSettings.Owner!);
            (await CountAsync(owner, table)).ShouldBe(1, $"{table}: still exactly the inserted row");
        }

        await using var check = await OpenAsync(TestDatabaseSettings.Owner!);
        (await ScalarAsync(check, "SELECT action FROM audit_logs")).ShouldBe("immutability.test");
        (await ScalarAsync(check, "SELECT succeeded::text FROM login_attempts")).ShouldBe("false");
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString)
    {
        TestDatabaseSettings.EnsureTargetsTestDatabase(connectionString, "connection");
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string?> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return (await command.ExecuteScalarAsync())?.ToString();
    }

    private static async Task<long> CountAsync(NpgsqlConnection connection, string table)
    {
        // The table name comes from the constant list above, never from input.
        await using var command = new NpgsqlCommand($"SELECT count(*) FROM {table}", connection);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}
