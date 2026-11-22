using System.Net;
using System.Text.Json;
using SecureLearn.Application.Features.Security;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Reports;

/// <summary>GET /api/admin/security/incidents: the kinds, the thresholds, the filters, the order and the paging.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class IncidentReportTests(TestDatabaseFixture database) : ReportTestBase(database)
{
    private const string Target = "target@example.edu";
    private Guid _targetId;
    private Guid _studentId;
    private Guid _roamerId;

    // One world with every kind of incident, plus near-misses that must NOT be flagged.
    private async Task SeedWorldAsync()
    {
        _targetId = await TestAccounts.CreateAsync(Factory, Target, TestAccounts.StrongPassword, "Target Person", true, RoleNames.Student);
        _studentId = await TestAccounts.CreateAsync(Factory, "student.denied@example.edu", TestAccounts.StrongPassword, "Denied Student", true, RoleNames.Student);
        _roamerId = await TestAccounts.CreateAsync(Factory, "roamer@example.edu", TestAccounts.StrongPassword, "Roamer", true, RoleNames.Student);
        var twoIpsId = await TestAccounts.CreateAsync(Factory, "twoips@example.edu", TestAccounts.StrongPassword, "Two Ips", true, RoleNames.Student);

        var seed = new List<object>();
        // 1. IP burst: 11 failures from IpA for 11 different emails inside 5 minutes -> flagged (more than 10).
        for (var i = 0; i < 11; i++)
        {
            seed.Add(Fail($"victim{i}@example.edu", IpA, Now.AddHours(-2).AddSeconds(i * 25)));
        }

        // 2. Near miss: exactly 10 failures from IpB inside 5 minutes -> NOT flagged (the rule is "more than 10").
        for (var i = 0; i < 10; i++)
        {
            seed.Add(Fail($"nearmiss{i}@example.edu", IpB, Now.AddHours(-3).AddSeconds(i * 25)));
        }

        // 3. Near miss: 11 failures from IpC but 20 minutes apart -> never 11 inside 15 minutes -> NOT flagged.
        for (var i = 0; i < 11; i++)
        {
            seed.Add(Fail($"slow{i}@example.edu", IpC, Now.AddHours(-10).AddMinutes(i * 20)));
        }

        // 4. Email burst: 11 failures for ONE email from 11 different addresses inside 10 minutes -> flagged by email only.
        for (var i = 0; i < 11; i++)
        {
            seed.Add(Fail(Target, System.Net.IPAddress.Parse($"192.0.2.{i + 1}"), Now.AddHours(-4).AddSeconds(i * 50)));
        }

        // 5. A lockout for the same account, from IpC.
        seed.Add(Fail(Target, IpC, Now.AddMinutes(-30), "locked_out"));

        // 6. An upload rejection (a server-written audit row) and 7. a user with sessions from three addresses.
        seed.Add(Audit(
            AuditActions.UploadRejected, Now.AddMinutes(-20), _studentId, "offering", Guid.NewGuid().ToString(),
            newValues: """{"purpose":"material","reason":"magic_bytes","sizeBytes":12}""", ip: IpA, correlationId: "corr-upload-1"));
        seed.Add(Session(_roamerId, IpA, Now.AddHours(-5)));
        seed.Add(Session(_roamerId, IpB, Now.AddHours(-4)));
        seed.Add(Session(_roamerId, IpC, Now.AddHours(-3)));
        seed.Add(Session(twoIpsId, IpA, Now.AddHours(-5)));
        seed.Add(Session(twoIpsId, IpB, Now.AddHours(-4)));
        await SeedAsync([.. seed]);

        // 8. A REAL access denial: a student calls a System Admin route.
        using var student = NewClient();
        (await student.LoginAsync("student.denied@example.edu", TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        (await StatusOfAsync("/api/admin/security/incidents", student)).ShouldBe(HttpStatusCode.Forbidden);
    }

    private static JsonElement[] OfType(JsonElement page, string type) =>
        page.GetProperty("items").EnumerateArray().Where(i => i.GetProperty("type").GetString() == type).ToArray();

    [DbFact]
    public async Task Every_kind_is_reported_with_the_right_facts_and_near_misses_are_not()
    {
        await SeedWorldAsync();

        var all = await OkJsonAsync($"/api/admin/security/incidents?{Around()}&pageSize=100");

        all.GetProperty("totalCount").GetInt32().ShouldBe(6);
        all.GetProperty("items").GetArrayLength().ShouldBe(6);

        var ipBurst = OfType(all, IncidentTypes.FailedLoginBurstIp).ShouldHaveSingleItem();
        ipBurst.GetProperty("ipAddress").GetString().ShouldBe(IpA.ToString());
        ipBurst.GetProperty("count").GetInt32().ShouldBe(11);
        ipBurst.GetProperty("userId").ValueKind.ShouldBe(JsonValueKind.Null);

        var emailBurst = OfType(all, IncidentTypes.FailedLoginBurstEmail).ShouldHaveSingleItem();
        emailBurst.GetProperty("userId").GetGuid().ShouldBe(_targetId);
        emailBurst.GetProperty("email").GetString().ShouldBe(Target);
        emailBurst.GetProperty("count").GetInt32().ShouldBe(11);

        var lockout = OfType(all, IncidentTypes.Lockout).ShouldHaveSingleItem();
        lockout.GetProperty("userId").GetGuid().ShouldBe(_targetId);
        lockout.GetProperty("email").GetString().ShouldBe(Target);
        lockout.GetProperty("ipAddress").GetString().ShouldBe(IpC.ToString());

        var denied = OfType(all, IncidentTypes.AccessDenied).ShouldHaveSingleItem();
        denied.GetProperty("userId").GetGuid().ShouldBe(_studentId);
        denied.GetProperty("email").GetString().ShouldBe("student.denied@example.edu");
        var detail = denied.GetProperty("detail").GetString()!;
        detail.ShouldContain("403 GET");
        detail.ShouldContain("api/admin/security/incidents");
        denied.GetProperty("correlationId").GetString().ShouldNotBeNullOrEmpty();

        var upload = OfType(all, IncidentTypes.UploadRejected).ShouldHaveSingleItem();
        upload.GetProperty("detail").GetString().ShouldBe("material: magic_bytes");
        upload.GetProperty("correlationId").GetString().ShouldBe("corr-upload-1");
        upload.GetProperty("ipAddress").GetString().ShouldBe(IpA.ToString());

        var roamer = OfType(all, IncidentTypes.UnusualSessionIps).ShouldHaveSingleItem();
        roamer.GetProperty("userId").GetGuid().ShouldBe(_roamerId);
        roamer.GetProperty("count").GetInt32().ShouldBe(3);

        // Newest first.
        var times = all.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("occurredAt").GetDateTimeOffset()).ToArray();
        times.ShouldBe(times.OrderByDescending(t => t).ToArray());
    }

    [DbFact]
    public async Task The_type_user_and_ip_filters_narrow_the_list()
    {
        await SeedWorldAsync();

        foreach (var type in IncidentTypes.All)
        {
            var page = await OkJsonAsync($"/api/admin/security/incidents?{Around()}&type={type}");
            page.GetProperty("totalCount").GetInt32().ShouldBe(1, type);
            page.GetProperty("items")[0].GetProperty("type").GetString().ShouldBe(type);
        }

        var byStudent = await OkJsonAsync($"/api/admin/security/incidents?{Around()}&userId={_studentId}");
        Strings(byStudent, "type").Order().ShouldBe([IncidentTypes.AccessDenied, IncidentTypes.UploadRejected]);

        var byTarget = await OkJsonAsync($"/api/admin/security/incidents?{Around()}&userId={_targetId}");
        Strings(byTarget, "type").Order().ShouldBe([IncidentTypes.FailedLoginBurstEmail, IncidentTypes.Lockout]);

        var byUnknownUser = await OkJsonAsync($"/api/admin/security/incidents?{Around()}&userId={Guid.NewGuid()}");
        byUnknownUser.GetProperty("totalCount").GetInt32().ShouldBe(0);

        var byIpA = await OkJsonAsync($"/api/admin/security/incidents?{Around()}&ip={IpA}");
        Strings(byIpA, "type").Order().ShouldBe([IncidentTypes.FailedLoginBurstIp, IncidentTypes.UploadRejected]);

        var byIpC = await OkJsonAsync($"/api/admin/security/incidents?{Around()}&ip={IpC}");
        Strings(byIpC, "type").ShouldBe([IncidentTypes.Lockout]); // IpC's 11 slow failures are not a burst
    }

    [DbFact]
    public async Task Paging_merges_the_sources_without_gaps_or_repeats()
    {
        await SeedWorldAsync();

        var whole = await OkJsonAsync($"/api/admin/security/incidents?{Around()}&pageSize=100");
        var expected = whole.GetProperty("items").EnumerateArray().Select(i => i.GetRawText()).ToArray();

        var pieced = new List<string>();
        for (var page = 1; page <= 3; page++)
        {
            var piece = await OkJsonAsync($"/api/admin/security/incidents?{Around()}&pageSize=2&page={page}");
            piece.GetProperty("totalCount").GetInt32().ShouldBe(6);
            piece.GetProperty("totalPages").GetInt32().ShouldBe(3);
            pieced.AddRange(piece.GetProperty("items").EnumerateArray().Select(i => i.GetRawText()));
        }

        pieced.ShouldBe(expected);
        (await OkJsonAsync($"/api/admin/security/incidents?{Around()}&pageSize=2&page=4")).GetProperty("items").GetArrayLength().ShouldBe(0);
    }

    [DbFact]
    public async Task Only_incidents_inside_the_window_are_listed()
    {
        await SeedWorldAsync();
        // An old burst, three days ago.
        await SeedAsync(Enumerable.Range(0, 11).Select(i => (object)Fail($"old{i}@example.edu", IpB, Now.AddDays(-3).AddSeconds(i * 10))).ToArray());

        var recent = await OkJsonAsync($"/api/admin/security/incidents?{Around()}&type={IncidentTypes.FailedLoginBurstIp}");
        recent.GetProperty("totalCount").GetInt32().ShouldBe(1);

        var wider = await OkJsonAsync($"/api/admin/security/incidents?from={Iso(Now.AddDays(-4))}&to={Iso(Now.AddHours(1))}&type={IncidentTypes.FailedLoginBurstIp}");
        wider.GetProperty("totalCount").GetInt32().ShouldBe(2);
        Strings(wider, "ipAddress").ShouldBe([IpA.ToString(), IpB.ToString()]);

        // The default window is the last 7 days: both bursts are inside it.
        var defaulted = await OkJsonAsync($"/api/admin/security/incidents?type={IncidentTypes.FailedLoginBurstIp}");
        defaulted.GetProperty("totalCount").GetInt32().ShouldBe(2);
    }

    [DbFact]
    public async Task Bad_filters_are_400()
    {
        foreach (var query in new[] { "type=nope", "ip=not-an-ip", "ip=1", "ip=10.0.0.1/8", "userId=abc", "page=101&pageSize=100" })
        {
            (await StatusOfAsync($"/api/admin/security/incidents?{Around()}&{query}")).ShouldBe(HttpStatusCode.BadRequest, query);
        }
    }
}
