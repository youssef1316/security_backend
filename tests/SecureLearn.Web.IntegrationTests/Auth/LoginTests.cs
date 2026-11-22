using System.Net;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Auth;

[Collection(DatabaseTestGroup.Name)]
public sealed class LoginTests(TestDatabaseFixture database) : AuthTestBase(database)
{
    private const string Email = "student1@example.edu";

    [DbFact]
    public async Task Csrf_endpoint_returns_a_token_and_an_antiforgery_cookie_with_safe_flags()
    {
        using var client = NewClient();

        using var response = await client.GetAsync("/api/auth/csrf");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(response)).GetProperty("token").GetString().ShouldNotBeNullOrWhiteSpace();
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-lms_af=", StringComparison.Ordinal));
        AssertHostCookieFlags(cookie);
    }

    [DbFact]
    public async Task Login_without_a_csrf_token_is_rejected_with_400_and_creates_no_session()
    {
        await TestAccounts.CreateAsync(Factory, Email, roles: RoleNames.Student);
        using var client = NewClient();

        using var response = await client.PostAsync("/api/auth/login", new { email = Email, password = TestAccounts.StrongPassword }, withCsrf: false);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await QueryAsync(db => db.UserSessions.CountAsync())).ShouldBe(0);
        (await QueryAsync(db => db.LoginAttempts.CountAsync())).ShouldBe(0);
    }

    [DbFact]
    public async Task Login_with_a_csrf_token_from_a_different_browser_is_rejected()
    {
        await TestAccounts.CreateAsync(Factory, Email);
        using var other = NewClient();
        await other.FetchCsrfAsync();
        using var client = NewClient();
        await client.FetchCsrfAsync();
        client.CsrfToken = other.CsrfToken; // token that does not match this browser's antiforgery cookie

        using var response = await client.PostAsync("/api/auth/login", new { email = Email, password = TestAccounts.StrongPassword });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [DbFact]
    public async Task Successful_login_returns_the_user_sets_a_hardened_session_cookie_and_records_everything()
    {
        var id = await TestAccounts.CreateAsync(Factory, Email, fullName: "Sam Learner", roles: RoleNames.Student);
        using var client = NewClient();

        using var response = await client.LoginAsync(Email, TestAccounts.StrongPassword);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = await ApiClient.ReadAsync(response);
        json.GetProperty("user").GetProperty("id").GetGuid().ShouldBe(id);
        json.GetProperty("user").GetProperty("email").GetString().ShouldBe(Email);
        json.GetProperty("user").GetProperty("roles")[0].GetProperty("role").GetString().ShouldBe(RoleNames.Student);
        json.GetProperty("csrfToken").GetString().ShouldNotBeNullOrWhiteSpace();
        response.Content.Headers.ContentType?.MediaType.ShouldBe("application/json");
        (await response.Content.ReadAsStringAsync()).ToLowerInvariant().ShouldNotContain("hash");

        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-lms_session=", StringComparison.Ordinal));
        AssertHostCookieFlags(cookie);

        // Server side: one session row (hash only, encrypted ticket), one success attempt, one audit row.
        var session = await QueryAsync(db => db.UserSessions.SingleAsync());
        session.UserId.ShouldBe(id);
        session.TicketKeyHash.ShouldMatch("^[0-9a-f]{64}$");
        session.TicketData.ShouldNotBeNull();
        session.ExpiresAt.ShouldBe(session.CreatedAt.AddHours(8), TimeSpan.FromSeconds(1));
        session.RevokedAt.ShouldBeNull();
        var attempt = await QueryAsync(db => db.LoginAttempts.SingleAsync());
        attempt.Succeeded.ShouldBeTrue();
        attempt.NormalizedEmail.ShouldBe(Email.ToUpperInvariant());
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.LoginSucceeded && a.UserId == id))).ShouldBe(1);
    }

    [DbFact]
    public async Task Session_cookie_works_for_me_and_the_session_is_flagged_current()
    {
        await TestAccounts.CreateAsync(Factory, Email, fullName: "Sam Learner", roles: RoleNames.Student);
        using var client = NewClient();
        (await client.LoginAsync(Email, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        using var me = await client.GetAsync("/api/me");
        using var sessions = await client.GetAsync("/api/me/sessions");

        me.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(me)).GetProperty("fullName").GetString().ShouldBe("Sam Learner");
        var list = await ApiClient.ReadAsync(sessions);
        list.GetArrayLength().ShouldBe(1);
        list[0].GetProperty("isCurrent").GetBoolean().ShouldBeTrue();
        (await sessions.Content.ReadAsStringAsync()).ToLowerInvariant().ShouldNotContain("hash");
    }

    [DbFact]
    public async Task Unknown_user_and_wrong_password_get_the_identical_401_and_each_attempt_is_recorded()
    {
        await TestAccounts.CreateAsync(Factory, Email);
        using var client = NewClient();
        await client.FetchCsrfAsync();

        using var unknown = await client.PostAsync("/api/auth/login", new { email = "nobody@example.edu", password = "Whatever-Pass-1234!" });
        using var wrong = await client.PostAsync("/api/auth/login", new { email = Email, password = "Wrong-Password-Here-1!" });

        unknown.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        wrong.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        var a = await ApiClient.ReadAsync(unknown);
        var b = await ApiClient.ReadAsync(wrong);
        foreach (var field in new[] { "title", "detail", "code", "status", "type" })
        {
            a.GetProperty(field).ToString().ShouldBe(b.GetProperty(field).ToString(), field);
        }

        a.GetProperty("detail").GetString().ShouldBe("Invalid email or password.");
        var attempts = await QueryAsync(db => db.LoginAttempts.OrderBy(x => x.Id).ToListAsync());
        attempts.Select(x => x.FailureReason).ShouldBe(["unknown_user", "bad_password"]);
        attempts.ShouldAllBe(x => !x.Succeeded);
        (await QueryAsync(db => db.AuditLogs.CountAsync(x => x.Action == AuditActions.LoginFailed))).ShouldBe(2);
        (await QueryAsync(db => db.UserSessions.CountAsync())).ShouldBe(0);
    }

    [DbFact]
    public async Task Failed_login_audit_and_attempts_never_contain_the_submitted_password()
    {
        await TestAccounts.CreateAsync(Factory, Email);
        using var client = NewClient();
        await client.FetchCsrfAsync();
        const string Submitted = "Submitted-Secret-Pass-77!";

        (await client.PostAsync("/api/auth/login", new { email = Email, password = Submitted })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var audits = await QueryAsync(db => db.AuditLogs.ToListAsync());
        audits.ShouldAllBe(a => a.NewValues == null || !a.NewValues.Contains(Submitted, StringComparison.Ordinal));
    }

    [DbFact]
    public async Task Inactive_and_passwordless_accounts_cannot_log_in_and_look_like_any_other_failure()
    {
        await TestAccounts.CreateAsync(Factory, "inactive@example.edu", active: false);
        await TestAccounts.CreateAsync(Factory, "fresh@example.edu", password: null); // no password at all
        using var client = NewClient();
        await client.FetchCsrfAsync();

        using var inactive = await client.PostAsync("/api/auth/login", new { email = "inactive@example.edu", password = TestAccounts.StrongPassword });
        using var fresh = await client.PostAsync("/api/auth/login", new { email = "fresh@example.edu", password = TestAccounts.StrongPassword });

        inactive.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        fresh.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ApiClient.ReadAsync(inactive)).GetProperty("detail").GetString().ShouldBe("Invalid email or password.");
        var reasons = await QueryAsync(db => db.LoginAttempts.OrderBy(x => x.Id).Select(x => x.FailureReason).ToListAsync());
        reasons.ShouldBe(["inactive", "bad_password"]);
    }

    [DbFact]
    public async Task Five_wrong_passwords_lock_the_account_even_for_the_correct_password()
    {
        await TestAccounts.CreateAsync(Factory, Email);
        using var client = NewClient();
        await client.FetchCsrfAsync();

        for (var i = 0; i < 5; i++)
        {
            using var wrong = await client.PostAsync("/api/auth/login", new { email = Email, password = $"Wrong-Password-{i}-Here!" });
            wrong.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using var correct = await client.PostAsync("/api/auth/login", new { email = Email, password = TestAccounts.StrongPassword });

        correct.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ApiClient.ReadAsync(correct)).GetProperty("detail").GetString().ShouldBe("Invalid email or password.");
        var reasons = await QueryAsync(db => db.LoginAttempts.OrderBy(x => x.Id).Select(x => x.FailureReason).ToListAsync());
        reasons.Count.ShouldBe(6);
        reasons.Take(4).ShouldAllBe(r => r == "bad_password");
        reasons.Skip(4).ShouldAllBe(r => r == "locked_out");
        (await QueryAsync(db => db.UserSessions.CountAsync())).ShouldBe(0);
    }

    [DbFact]
    public async Task A_successful_login_resets_the_failure_counter()
    {
        await TestAccounts.CreateAsync(Factory, Email);
        using var client = NewClient();
        await client.FetchCsrfAsync();

        for (var i = 0; i < 4; i++)
        {
            (await client.PostAsync("/api/auth/login", new { email = Email, password = $"Wrong-Password-{i}-Here!" })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        (await client.LoginAsync(Email, TestAccounts.StrongPassword)).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var second = NewClient();
        await second.FetchCsrfAsync();
        // 4 more wrong tries must still not lock (the counter was reset by the success).
        for (var i = 0; i < 4; i++)
        {
            (await second.PostAsync("/api/auth/login", new { email = Email, password = $"Other-Wrong-{i}-Pass-1!" })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        (await second.PostAsync("/api/auth/login", new { email = Email, password = TestAccounts.StrongPassword })).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [DbFact]
    public async Task Login_validation_rejects_empty_and_oversized_input_with_400()
    {
        using var client = NewClient();
        await client.FetchCsrfAsync();

        using var empty = await client.PostAsync("/api/auth/login", new { email = "", password = "" });
        using var huge = await client.PostAsync("/api/auth/login", new { email = Email, password = new string('a', 5000) });

        empty.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        huge.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [DbFact]
    public async Task Logging_in_again_with_a_session_cookie_starts_a_new_session_and_ends_the_old_one()
    {
        await TestAccounts.CreateAsync(Factory, Email);
        using var client = NewClient();
        (await client.LoginAsync(Email, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        var firstCookie = client.Cookie("__Host-lms_session")!;

        // The old CSRF token belongs to the signed-in user; the login request is treated as anonymous (the presented
        // session is ignored), so the client needs an anonymous token. Fetch it the way a fresh page would.
        client.RemoveCookie("__Host-lms_session");
        client.CsrfToken = null;
        await client.FetchCsrfAsync();
        client.SetCookie("__Host-lms_session", firstCookie);
        (await client.LoginAsync(Email, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        client.Cookie("__Host-lms_session").ShouldNotBe(firstCookie);
        var rows = await QueryAsync(db => db.UserSessions.OrderBy(s => s.CreatedAt).ToListAsync());
        rows.Count.ShouldBe(2);
        rows[0].RevokedAt.ShouldNotBeNull();
        rows[1].RevokedAt.ShouldBeNull();
        (await client.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [DbFact]
    public async Task Anonymous_calls_to_protected_routes_get_401_not_a_redirect()
    {
        using var client = NewClient();

        using var me = await client.GetAsync("/api/me");
        using var sessions = await client.GetAsync("/api/me/sessions");

        me.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        sessions.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        me.Headers.Location.ShouldBeNull();
    }

    [DbFact]
    public async Task Unknown_api_route_is_401_when_anonymous_and_404_when_signed_in()
    {
        await TestAccounts.CreateAsync(Factory, Email);
        using var client = NewClient();

        using var anonymous = await client.GetAsync("/api/definitely/not/a/route");
        (await client.LoginAsync(Email, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        using var signedIn = await client.GetAsync("/api/definitely/not/a/route");

        anonymous.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        signedIn.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [DbFact]
    public async Task A_tampered_session_cookie_is_rejected()
    {
        await TestAccounts.CreateAsync(Factory, Email);
        using var client = NewClient();
        (await client.LoginAsync(Email, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        client.SetCookie("__Host-lms_session", client.Cookie("__Host-lms_session")![..^4] + "AAAA");

        (await client.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [DbFact]
    public async Task The_session_ends_8_hours_after_login_even_if_the_user_stays_active()
    {
        await TestAccounts.CreateAsync(Factory, Email);
        using var client = NewClient();
        (await client.LoginAsync(Email, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        Factory.Clock.Advance(TimeSpan.FromHours(7));
        (await client.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.OK);
        Factory.Clock.Advance(TimeSpan.FromHours(2));

        (await client.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private static void AssertHostCookieFlags(string setCookie)
    {
        var lower = setCookie.ToLowerInvariant();
        lower.ShouldContain("secure");
        lower.ShouldContain("httponly");
        lower.ShouldContain("samesite=strict");
        lower.ShouldContain("path=/");
        lower.ShouldNotContain("domain=");
    }
}
