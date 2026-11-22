using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Auth;

/// <summary>
/// Temporary passwords (D61-D63): login flag, the "must change" gate on every other route, the allowed routes, clearing
/// the flag, expiry, and the rule that the password never reaches the audit table or the logs.
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class TemporaryPasswordTests(TestDatabaseFixture database) : AuthTestBase(database)
{
    private const string Email = "new.director@example.edu";

    private static string BodyPassword(JsonElement created) => created.GetProperty("temporaryPassword").GetString()!;

    private Task<Guid> CreateTemporaryDirectorAsync(string email = Email) =>
        TestAccounts.CreateWithTemporaryPasswordAsync(
            Factory, email, Factory.Clock.UtcNow.AddHours(72), fullName: "Dana Director", roles: RoleNames.CourseDirector);

    private async Task<ApiClient> LoginAsync(string email, string password)
    {
        var client = NewClient();
        (await client.LoginAsync(email, password)).EnsureSuccessStatusCode();
        return client;
    }

    // ---------- login ----------

    [DbFact]
    public async Task Login_with_a_temporary_password_succeeds_and_says_the_password_must_be_changed()
    {
        await CreateTemporaryDirectorAsync();
        using var client = NewClient();

        using var login = await client.LoginAsync(Email, TestAccounts.StrongPassword);

        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(login)).GetProperty("user").GetProperty("mustChangePassword").GetBoolean().ShouldBeTrue();
        using var me = await client.GetAsync("/api/me");
        me.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(me)).GetProperty("mustChangePassword").GetBoolean().ShouldBeTrue();
    }

    [DbFact]
    public async Task An_ordinary_account_is_not_asked_to_change_its_password()
    {
        await TestAccounts.CreateAsync(Factory, "regular@example.edu", roles: RoleNames.Student);
        using var client = NewClient();

        using var login = await client.LoginAsync("regular@example.edu", TestAccounts.StrongPassword);

        (await ApiClient.ReadAsync(login)).GetProperty("user").GetProperty("mustChangePassword").GetBoolean().ShouldBeFalse();
        (await QueryAsync(db => db.Users.SingleAsync())).MustChangePassword.ShouldBeFalse(); // the column default
    }

    [DbFact]
    public async Task An_expired_temporary_password_is_the_generic_401_with_a_login_attempt_row_and_no_session()
    {
        await TestAccounts.CreateWithTemporaryPasswordAsync(Factory, Email, Factory.Clock.UtcNow.AddHours(72));
        using var client = NewClient();
        await client.FetchCsrfAsync();

        Factory.Clock.Advance(TimeSpan.FromHours(71));
        using var stillValid = await client.PostAsync("/api/auth/login", new { email = Email, password = TestAccounts.StrongPassword });
        stillValid.StatusCode.ShouldBe(HttpStatusCode.OK);

        Factory.Clock.Advance(TimeSpan.FromHours(2)); // 73 h after creation
        using var other = NewClient();
        await other.FetchCsrfAsync();
        using var expired = await other.PostAsync("/api/auth/login", new { email = Email, password = TestAccounts.StrongPassword });
        using var wrong = await other.PostAsync("/api/auth/login", new { email = Email, password = "Not-The-Password-12!" });

        expired.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        var body = await ApiClient.ReadAsync(expired);
        body.GetProperty("detail").GetString().ShouldBe("Invalid email or password.");
        body.GetProperty("code").GetString().ShouldBe("auth.invalid_credentials");
        // Same answer as a plain wrong password; no cookie was issued.
        (await ApiClient.ReadAsync(wrong)).GetProperty("detail").GetString().ShouldBe("Invalid email or password.");
        other.Cookie("__Host-lms_session").ShouldBeNull();

        // login_attempts uses the guide's reason; the audit row carries the precise one for the System Admin.
        var attempts = await QueryAsync(db => db.LoginAttempts.OrderBy(a => a.Id).Select(a => new { a.Succeeded, a.FailureReason }).ToListAsync());
        attempts.Select(a => (a.Succeeded, a.FailureReason)).ToList().ShouldBe([(true, null), (false, "bad_password"), (false, "bad_password")]);
        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().Where(a => a.Action == AuditActions.LoginFailed).OrderBy(a => a.Id).ToListAsync());
        audit.Count.ShouldBe(2);
        JsonDocument.Parse(audit[0].NewValues!).RootElement.GetProperty("reason").GetString().ShouldBe("temp_password_expired");
        JsonDocument.Parse(audit[1].NewValues!).RootElement.GetProperty("reason").GetString().ShouldBe("bad_password");
    }

    [DbFact]
    public async Task An_expired_temporary_password_does_not_count_towards_lockout()
    {
        await TestAccounts.CreateWithTemporaryPasswordAsync(Factory, Email, Factory.Clock.UtcNow.AddHours(1));
        Factory.Clock.Advance(TimeSpan.FromHours(2));
        using var client = NewClient();
        await client.FetchCsrfAsync();

        for (var i = 0; i < 6; i++)
        {
            using var response = await client.PostAsync("/api/auth/login", new { email = Email, password = TestAccounts.StrongPassword });
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        (await QueryAsync(db => db.Users.SingleAsync())).AccessFailedCount.ShouldBe(0);
        (await QueryAsync(db => db.LoginAttempts.CountAsync(a => a.FailureReason == "locked_out"))).ShouldBe(0);
    }

    // ---------- the gate ----------

    [DbFact]
    public async Task While_a_change_is_required_every_other_authenticated_route_is_403_password_change_required()
    {
        await CreateTemporaryDirectorAsync();
        await TestAccounts.CreateWithTemporaryPasswordAsync(
            Factory, "new.admin@example.edu", Factory.Clock.UtcNow.AddHours(72), fullName: "Alex Admin", roles: RoleNames.SystemAdmin);
        var someId = Guid.NewGuid();

        var routes = new (HttpMethod Method, string Url, object? Body)[]
        {
            (HttpMethod.Get, "/api/staff-directory", null),
            (HttpMethod.Get, "/api/director/offerings", null),
            (HttpMethod.Get, "/api/me/sessions", null),
            (HttpMethod.Delete, $"/api/me/sessions/{someId}", null),
            (HttpMethod.Get, "/api/admin/users", null),
            (HttpMethod.Post, "/api/admin/users", new { email = "x@example.edu", fullName = "X Y" }),
            (HttpMethod.Post, $"/api/admin/users/{someId}/temporary-password", new { }),
            (HttpMethod.Get, "/api/no-such-route", null), // unknown routes are gated too
        };
        foreach (var email in new[] { Email, "new.admin@example.edu" })
        {
            using var client = await LoginAsync(email, TestAccounts.StrongPassword);
            foreach (var (method, url, body) in routes)
            {
                using var response = await client.SendAsync(method, url, body);
                response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{email}: {method} {url}");
                var problem = await ApiClient.ReadAsync(response);
                problem.GetProperty("code").GetString().ShouldBe("password.change_required", $"{method} {url}");
                problem.GetProperty("status").GetInt32().ShouldBe(403);
                problem.GetProperty("correlationId").GetString().ShouldNotBeNullOrEmpty();
            }
        }

        (await QueryAsync(db => db.Users.CountAsync())).ShouldBe(2); // nothing was created through the blocked POST
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.AccessDenied))).ShouldBeGreaterThan(0);
    }

    [DbFact]
    public async Task The_allowed_routes_still_work_while_a_change_is_required()
    {
        await CreateTemporaryDirectorAsync();
        using var client = await LoginAsync(Email, TestAccounts.StrongPassword);

        (await client.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync("/api/auth/csrf")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync("/healthz")).StatusCode.ShouldBe(HttpStatusCode.OK);
        // POST /api/me/password is reachable: a wrong current password is a normal 400, not the gate's 403.
        using var wrong = await client.PostAsync("/api/me/password", new { currentPassword = "Not-The-Password-12!", newPassword = TestAccounts.OtherStrongPassword });
        wrong.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        using var logout = await client.PostAsync("/api/auth/logout");
        logout.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await client.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [DbFact]
    public async Task Changing_the_password_clears_the_flag_keeps_this_session_and_opens_the_other_routes()
    {
        var id = await CreateTemporaryDirectorAsync();
        using var client = await LoginAsync(Email, TestAccounts.StrongPassword);
        using var otherBrowser = await LoginAsync(Email, TestAccounts.StrongPassword);
        (await client.GetAsync("/api/staff-directory")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        using var change = await client.PostAsync("/api/me/password",
            new { currentPassword = TestAccounts.StrongPassword, newPassword = TestAccounts.OtherStrongPassword });

        change.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var row = await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id));
        row.MustChangePassword.ShouldBeFalse();
        row.TempPasswordExpiresAt.ShouldBeNull();
        // The same cookie now works everywhere (the session ticket was re-issued without the flag) ...
        (await client.GetAsync("/api/staff-directory")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(await client.GetAsync("/api/me"))).GetProperty("mustChangePassword").GetBoolean().ShouldBeFalse();
        // ... the other session is revoked (a stale cookie cannot be used), and the old password is dead.
        (await otherBrowser.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        using var again = NewClient();
        (await again.LoginAsync(Email, TestAccounts.StrongPassword)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        using var fresh = NewClient();
        using var login = await fresh.LoginAsync(Email, TestAccounts.OtherStrongPassword);
        (await ApiClient.ReadAsync(login)).GetProperty("user").GetProperty("mustChangePassword").GetBoolean().ShouldBeFalse();
    }

    [DbFact]
    public async Task A_refused_password_change_keeps_the_gate_closed_and_the_flags_set()
    {
        var id = await CreateTemporaryDirectorAsync();
        using var client = await LoginAsync(Email, TestAccounts.StrongPassword);

        // The new password must differ from the temporary one, follow the rules, and the current one must be right.
        using var same = await client.PostAsync("/api/me/password",
            new { currentPassword = TestAccounts.StrongPassword, newPassword = TestAccounts.StrongPassword });
        using var weak = await client.PostAsync("/api/me/password",
            new { currentPassword = TestAccounts.StrongPassword, newPassword = "short" });
        using var wrong = await client.PostAsync("/api/me/password",
            new { currentPassword = "Not-The-Password-12!", newPassword = TestAccounts.OtherStrongPassword });

        same.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        weak.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        wrong.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var row = await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id));
        row.MustChangePassword.ShouldBeTrue();
        row.TempPasswordExpiresAt.ShouldNotBeNull();
        (await client.GetAsync("/api/staff-directory")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        // Those failed attempts must not have left a modified user behind for a later save (audit writes) to store.
        (await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id))).MustChangePassword.ShouldBeTrue();
    }

    // ---------- the secret never leaks ----------

    [DbFact]
    public async Task The_temporary_password_never_appears_in_audit_logs_or_in_the_logs()
    {
        var adminId = await TestAccounts.CreateAsync(Factory, "root.admin@example.edu", TestAccounts.StrongPassword, "Root Admin", true, RoleNames.SystemAdmin);
        using var admin = await LoginAsync("root.admin@example.edu", TestAccounts.StrongPassword);

        // create -> first login -> change -> admin reset -> login with the reset password.
        using var response = await admin.PostAsync("/api/admin/users", new { email = "flow.user@example.edu", fullName = "Flo User", role = "Student" });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = await ApiClient.ReadAsync(response);
        var userId = created.GetProperty("user").GetProperty("id").GetGuid();
        var first = BodyPassword(created);
        using var user = await LoginAsync("flow.user@example.edu", first);
        (await user.PostAsync("/api/me/password", new { currentPassword = first, newPassword = TestAccounts.OtherStrongPassword })).EnsureSuccessStatusCode();
        using var reset = await admin.PostAsync($"/api/admin/users/{userId}/temporary-password");
        reset.StatusCode.ShouldBe(HttpStatusCode.OK);
        var second = (await ApiClient.ReadAsync(reset)).GetProperty("temporaryPassword").GetString()!;
        using var again = await LoginAsync("flow.user@example.edu", second);

        first.ShouldNotBe(second);
        var rows = await QueryAsync(db => db.AuditLogs.AsNoTracking().ToListAsync());
        var audit = string.Join('\n', rows.Select(a => $"{a.Action} {a.EntityType} {a.EntityId} {a.OldValues} {a.NewValues}"));
        var logs = Factory.Logs.Everything();
        foreach (var secret in new[] { first, second, TestAccounts.StrongPassword, TestAccounts.OtherStrongPassword })
        {
            audit.ShouldNotContain(secret);
            logs.ShouldNotContain(secret);
        }

        // The stored hashes are not in the audit table or logs either.
        foreach (var hash in (await QueryAsync(db => db.Users.AsNoTracking().Select(u => u.PasswordHash).ToListAsync())).OfType<string>())
        {
            audit.ShouldNotContain(hash);
            logs.ShouldNotContain(hash);
        }

        adminId.ShouldNotBe(Guid.Empty);
    }

    // ---------- schema (migration ReplaceActivationWithTemporaryPasswords) ----------

    [DbFact]
    public async Task The_migration_dropped_the_activation_tokens_table_and_added_the_two_user_columns()
    {
        var table = await QueryAsync(db => db.Database.SqlQuery<string?>($"SELECT to_regclass('public.activation_tokens')::text AS \"Value\"").SingleAsync());
        var columns = await QueryAsync(db => db.Database
            .SqlQuery<string>($"SELECT attname AS \"Value\" FROM pg_attribute WHERE attrelid = 'public.users'::regclass AND attname IN ('must_change_password', 'temp_password_expires_at') ORDER BY attname")
            .ToListAsync());

        table.ShouldBeNull();
        columns.ShouldBe(["must_change_password", "temp_password_expires_at"]);
    }
}
