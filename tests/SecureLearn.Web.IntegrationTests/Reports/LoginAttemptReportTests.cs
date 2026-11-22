using System.Net;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Reports;

/// <summary>GET /api/admin/security/login-attempts: filters, window edges, order and paging.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class LoginAttemptReportTests(TestDatabaseFixture database) : ReportTestBase(database)
{
    private async Task<Guid> SeedAsync20Async()
    {
        var known = await TestAccounts.CreateAsync(Factory, "known.user@example.edu", TestAccounts.StrongPassword, "Known", true);
        var t = Now.AddHours(-6);
        var rows = new List<object>
        {
            Fail("known.user@example.edu", IpA, t.AddMinutes(1)),
            Fail("known.user@example.edu", IpB, t.AddMinutes(2), "locked_out"),
            Ok("known.user@example.edu", IpA, t.AddMinutes(3)),
            Fail("ghost@example.edu", IpC, t.AddMinutes(4), "unknown_user"),
            Fail("100%_sure@example.edu", IpC, t.AddMinutes(5)),
            Fail("1000sure@example.edu", IpC, t.AddMinutes(5)),   // same instant as the row above: the tie is broken by id, newest id first
            Fail("old@example.edu", IpA, Now.AddDays(-2)),         // outside "around"
        };
        await SeedAsync([.. rows]);
        return known;
    }

    [DbFact]
    public async Task Filters_by_email_ip_and_outcome_and_matches_wildcards_literally()
    {
        var known = await SeedAsync20Async();
        var around = Around();

        var all = await OkJsonAsync($"/api/admin/security/login-attempts?{around}&pageSize=100");
        // 6 seeded inside the window + the admin's own successful login (and the 'known' account was created without logging in).
        all.GetProperty("totalCount").GetInt32().ShouldBe(7);

        var byEmail = await OkJsonAsync($"/api/admin/security/login-attempts?{around}&email=KNOWN.user");
        byEmail.GetProperty("totalCount").GetInt32().ShouldBe(3);
        foreach (var item in byEmail.GetProperty("items").EnumerateArray())
        {
            item.GetProperty("userId").GetGuid().ShouldBe(known);
            item.GetProperty("normalizedEmail").GetString().ShouldBe("KNOWN.USER@EXAMPLE.EDU");
        }

        var ghost = await OkJsonAsync($"/api/admin/security/login-attempts?{around}&email=ghost");
        ghost.GetProperty("items")[0].GetProperty("userId").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        ghost.GetProperty("items")[0].GetProperty("failureReason").GetString().ShouldBe("unknown_user");

        // % and _ are matched as plain characters, not as wildcards.
        (await OkJsonAsync($"/api/admin/security/login-attempts?{around}&email=%25")).GetProperty("totalCount").GetInt32().ShouldBe(1);
        (await OkJsonAsync($"/api/admin/security/login-attempts?{around}&email=100%25_sure")).GetProperty("totalCount").GetInt32().ShouldBe(1);
        (await OkJsonAsync($"/api/admin/security/login-attempts?{around}&email=1_0")).GetProperty("totalCount").GetInt32().ShouldBe(0);

        var byIp = await OkJsonAsync($"/api/admin/security/login-attempts?{around}&ip={IpC}");
        byIp.GetProperty("totalCount").GetInt32().ShouldBe(3);

        var failures = await OkJsonAsync($"/api/admin/security/login-attempts?{around}&outcome=failure&pageSize=100");
        failures.GetProperty("totalCount").GetInt32().ShouldBe(5);
        var successes = await OkJsonAsync($"/api/admin/security/login-attempts?{around}&outcome=SUCCESS&pageSize=100");
        successes.GetProperty("totalCount").GetInt32().ShouldBe(2); // the seeded one and the admin's login
        Strings(successes, "failureReason").ShouldAllBe(reason => reason == "(null)");
    }

    [DbFact]
    public async Task The_window_includes_from_excludes_to_and_orders_newest_first_with_a_stable_tie_break()
    {
        await SeedAsync20Async();
        var t = Now.AddHours(-6);

        // from = the first seeded second (inclusive), to = the row at minute 5 (exclusive): minutes 1..4 are in.
        var window = await OkJsonAsync($"/api/admin/security/login-attempts?from={Iso(t.AddMinutes(1))}&to={Iso(t.AddMinutes(5))}&pageSize=100");
        window.GetProperty("totalCount").GetInt32().ShouldBe(4);

        var ordered = await OkJsonAsync($"/api/admin/security/login-attempts?from={Iso(t)}&to={Iso(t.AddMinutes(10))}&pageSize=100");
        var times = ordered.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("attemptedAt").GetDateTimeOffset()).ToArray();
        times.ShouldBe(times.OrderByDescending(x => x).ToArray());
        var ids = ordered.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt64()).ToArray();
        // The two rows of the same instant: the later insert (higher id) comes first.
        var tied = ordered.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("attemptedAt").GetDateTimeOffset() == t.AddMinutes(5)).ToArray();
        tied.Length.ShouldBe(2);
        tied[0].GetProperty("id").GetInt64().ShouldBeGreaterThan(tied[1].GetProperty("id").GetInt64());
        ids.Distinct().Count().ShouldBe(ids.Length);

        // Paging one by one reproduces the whole list exactly.
        var whole = ordered.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt64()).ToArray();
        var pieced = new List<long>();
        for (var page = 1; page <= whole.Length; page++)
        {
            var one = await OkJsonAsync($"/api/admin/security/login-attempts?from={Iso(t)}&to={Iso(t.AddMinutes(10))}&pageSize=1&page={page}");
            pieced.Add(one.GetProperty("items")[0].GetProperty("id").GetInt64());
        }

        pieced.ShouldBe(whole);
        (await StatusOfAsync($"/api/admin/security/login-attempts?{Around()}&page=2000")).ShouldBe(HttpStatusCode.OK);
    }
}
