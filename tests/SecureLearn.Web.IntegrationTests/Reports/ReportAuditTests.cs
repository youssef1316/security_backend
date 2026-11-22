using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Reports;

/// <summary>Viewing a report is itself audited: one row per call, with the shape of the query and no personal filter values.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class ReportAuditTests(TestDatabaseFixture database) : ReportTestBase(database)
{
    private Task<AuditLog[]> ReportRowsAsync() =>
        QueryAsync(async db => await db.AuditLogs.AsNoTracking()
            .Where(a => a.Action == AuditActions.ReportView || a.Action == AuditActions.ReportExport)
            .OrderBy(a => a.Id).ToArrayAsync());

    [DbFact]
    public async Task Every_report_call_writes_one_audit_row_naming_the_report_the_window_and_the_filter_names_only()
    {
        const string email = "someone.private@example.edu";
        const string ip = "203.0.113.77";
        var window = Around();
        var target = Guid.NewGuid();

        await OkJsonAsync($"/api/admin/security/incidents?{window}&type=lockout&ip={ip}&page=2&pageSize=5");
        await OkJsonAsync($"/api/admin/security/login-attempts?{window}&email={email}&ip={ip}&outcome=failure");
        await OkJsonAsync($"/api/admin/security/audit-logs?{window}&action=user.update&userId={target}");
        await OkJsonAsync($"/api/admin/reports/access?{window}");
        using var csv = await Admin.GetAsync($"/api/admin/reports/access.csv?{window}");
        csv.StatusCode.ShouldBe(HttpStatusCode.OK);

        var rows = await ReportRowsAsync();
        rows.Select(r => (r.Action, r.EntityId)).ShouldBe(
        [
            (AuditActions.ReportView, "security_incidents"),
            (AuditActions.ReportView, "security_login_attempts"),
            (AuditActions.ReportView, "security_audit_logs"),
            (AuditActions.ReportView, "access_report"),
            (AuditActions.ReportExport, "access_report"),
        ]);
        rows.ShouldAllBe(r => r.UserId == AdminId && r.EntityType == "report" && r.OldValues == null && !string.IsNullOrEmpty(r.CorrelationId));

        var incidents = JsonDocument.Parse(rows[0].NewValues!).RootElement;
        incidents.GetProperty("page").GetInt32().ShouldBe(2);
        incidents.GetProperty("pageSize").GetInt32().ShouldBe(5);
        incidents.GetProperty("from").GetDateTimeOffset().ShouldBeLessThan(incidents.GetProperty("to").GetDateTimeOffset());
        incidents.GetProperty("filters").EnumerateArray().Select(f => f.GetString()).ShouldBe(["type", "ip"]);

        JsonDocument.Parse(rows[1].NewValues!).RootElement.GetProperty("filters").EnumerateArray().Select(f => f.GetString()).ShouldBe(["email", "ip", "outcome"]);
        var audit = JsonDocument.Parse(rows[2].NewValues!).RootElement;
        audit.GetProperty("filters").EnumerateArray().Select(f => f.GetString()).ShouldBe(["action", "userId"]);
        audit.GetProperty("userId").GetGuid().ShouldBe(target); // the one value kept: whose records were looked at
        JsonDocument.Parse(rows[4].NewValues!).RootElement.TryGetProperty("page", out _).ShouldBeFalse(); // an export has no page

        // No typed personal value (email, IP address) reached the audit table.
        foreach (var row in rows)
        {
            (row.NewValues ?? string.Empty).ShouldNotContain(email, Case.Insensitive);
            (row.NewValues ?? string.Empty).ShouldNotContain(ip, Case.Insensitive);
        }
    }

    [DbFact]
    public async Task Refused_and_failed_requests_write_no_report_row_and_the_rows_show_up_in_the_audit_log_report()
    {
        foreach (var bad in new[]
                 {
                     $"/api/admin/security/incidents?from={Iso(Now.AddDays(-200))}", "/api/admin/security/audit-logs?pageSize=1000",
                     "/api/admin/security/login-attempts?ip=zzz", $"/api/admin/reports/access?userId={Guid.NewGuid()}",
                     $"/api/admin/reports/access.csv?userId={Guid.NewGuid()}",
                 })
        {
            (await StatusOfAsync(bad)).ShouldNotBe(HttpStatusCode.OK, bad);
        }

        (await ReportRowsAsync()).ShouldBeEmpty();

        await OkJsonAsync("/api/admin/security/incidents");
        var log = await OkJsonAsync($"/api/admin/security/audit-logs?{Around()}&action=report.view");
        log.GetProperty("totalCount").GetInt32().ShouldBe(1);
        log.GetProperty("items")[0].GetProperty("userEmail").GetString().ShouldBe(AdminAddress);
        log.GetProperty("items")[0].GetProperty("entityId").GetString().ShouldBe("security_incidents");
    }
}
