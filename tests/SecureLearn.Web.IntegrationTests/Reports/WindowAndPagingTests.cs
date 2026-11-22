using System.Net;
using SecureLearn.Application.Features.Security;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Reports;

/// <summary>The bounded time window (default, 90 days, bad input) and the page bounds, on every report route.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class WindowAndPagingTests(TestDatabaseFixture database) : ReportTestBase(database)
{
    private static readonly string[] Routes =
    [
        "/api/admin/security/incidents",
        "/api/admin/security/login-attempts",
        "/api/admin/security/audit-logs",
        "/api/admin/reports/access",
        "/api/admin/reports/access.csv",
    ];

    private static readonly string[] PagedRoutes = [.. Routes.Where(r => !r.EndsWith(".csv", StringComparison.Ordinal))];

    [DbFact]
    public async Task A_window_longer_than_90_days_is_400_and_exactly_90_days_is_fine()
    {
        var to = Now;
        foreach (var route in Routes)
        {
            (await StatusOfAsync($"{route}?from={Iso(to.AddDays(-90).AddSeconds(-1))}&to={Iso(to)}")).ShouldBe(HttpStatusCode.BadRequest, $"{route} 90d+1s");
            (await StatusOfAsync($"{route}?from={Iso(to.AddDays(-400))}&to={Iso(to)}")).ShouldBe(HttpStatusCode.BadRequest, $"{route} 400d");
            (await StatusOfAsync($"{route}?from={Iso(to.AddDays(-90))}&to={Iso(to)}")).ShouldBe(HttpStatusCode.OK, $"{route} 90d");
            // Only 'from' sent: 'to' is now, so a date 91 days back is too wide, 89 is fine.
            (await StatusOfAsync($"{route}?from={Iso(Now.AddDays(-91))}")).ShouldBe(HttpStatusCode.BadRequest, $"{route} from-only 91d");
            (await StatusOfAsync($"{route}?from={Iso(Now.AddDays(-89))}")).ShouldBe(HttpStatusCode.OK, $"{route} from-only 89d");
        }

        using var response = await Admin.GetAsync($"/api/admin/security/audit-logs?from={Iso(to.AddDays(-120))}&to={Iso(to)}");
        var body = await SecureLearn.Web.IntegrationTests.Auth.ApiClient.ReadAsync(response);
        body.GetProperty("errors").GetProperty("from")[0].GetString()!.ShouldContain("90 days");
    }

    [DbFact]
    public async Task A_missing_window_defaults_to_the_last_7_days_and_bad_dates_are_400()
    {
        foreach (var route in Routes)
        {
            (await StatusOfAsync(route)).ShouldBe(HttpStatusCode.OK, route);
            (await StatusOfAsync($"{route}?to={Iso(Now)}")).ShouldBe(HttpStatusCode.OK, $"{route} to-only");
            (await StatusOfAsync($"{route}?from={Now.AddDays(-5):yyyy-MM-dd}")).ShouldBe(HttpStatusCode.OK, $"{route} date-only from");

            foreach (var bad in new[] { "from=yesterday", "from=2026-13-40", "to=", "from=2026-02-01&to=2026-01-01", "from=2026-01-01&to=2026-01-01", "to=%00" })
            {
                // "to=" (empty) falls back to the default; the others are refused.
                var expected = bad == "to=" ? HttpStatusCode.OK : HttpStatusCode.BadRequest;
                (await StatusOfAsync($"{route}?{bad}")).ShouldBe(expected, $"{route}?{bad}");
            }
        }
    }

    [DbFact]
    public async Task Page_and_page_size_are_bounded_on_every_paged_route()
    {
        foreach (var route in PagedRoutes)
        {
            foreach (var bad in new[] { "page=0", "page=-1", "page=100001", "pageSize=0", "pageSize=101", "pageSize=-5", "page=abc", "pageSize=1.5" })
            {
                (await StatusOfAsync($"{route}?{Around()}&{bad}")).ShouldBe(HttpStatusCode.BadRequest, $"{route}?{bad}");
            }

            var largest = await OkJsonAsync($"{route}?{Around()}&pageSize=100&page=1");
            largest.GetProperty("pageSize").GetInt32().ShouldBe(100);
            (await OkJsonAsync($"{route}?{Around()}&pageSize=1")).GetProperty("pageSize").GetInt32().ShouldBe(1);
        }

        // Incidents merge several tables in memory, so how deep a page may reach is bounded as well.
        (await StatusOfAsync($"/api/admin/security/incidents?{Around()}&page=101&pageSize=100")).ShouldBe(HttpStatusCode.BadRequest);
        (await StatusOfAsync($"/api/admin/security/incidents?{Around()}&page=100&pageSize=100")).ShouldBe(HttpStatusCode.OK);
        SecurityReportRules.MaxIncidentDepth.ShouldBe(10_000);
    }

    [DbFact]
    public async Task Filter_text_is_validated()
    {
        var longText = new string('a', 300);
        foreach (var query in new[]
                 {
                     "/api/admin/security/audit-logs?action=drop table", "/api/admin/security/audit-logs?action=a%27b",
                     $"/api/admin/security/audit-logs?action={new string('a', 65)}", "/api/admin/security/audit-logs?entityType=x%20y",
                     "/api/admin/security/audit-logs?ip=999.1.1.1", "/api/admin/security/audit-logs?userId=not-a-guid",
                     $"/api/admin/security/login-attempts?email={longText}", "/api/admin/security/login-attempts?email=a%0Ab",
                     "/api/admin/security/login-attempts?outcome=maybe", "/api/admin/security/login-attempts?ip=::g",
                     "/api/admin/reports/access?userId=nope",
                 })
        {
            (await StatusOfAsync(query)).ShouldBe(HttpStatusCode.BadRequest, query);
        }
    }
}
