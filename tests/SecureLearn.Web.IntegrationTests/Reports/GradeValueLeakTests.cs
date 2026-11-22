using System.Net;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;
using SecureLearn.Web.IntegrationTests.Grading;
using Microsoft.EntityFrameworkCore;

namespace SecureLearn.Web.IntegrationTests.Reports;

/// <summary>
/// "The report contains no grade values": a grade is drafted, published and edited by the Course Director through the real API
/// (so the audit rows hold the real old and new marks), then every System Admin report is read and searched for the values.
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class GradeValueLeakTests(TestDatabaseFixture database) : GradingTestBase(database)
{
    private const string DraftFeedback = "ZZZ-leak-feedback-draft";
    private const string FinalFeedback = "ZZZ-leak-feedback-final";

    [DbFact]
    public async Task No_report_contains_a_mark_or_feedback_but_grade_actions_are_still_listed()
    {
        var world = await NewWorldAsync();
        var submission = await SubmitOkAsync(world.Student, OfferingId, world.Assignment);
        await DraftOkAsync(world.Ta, OfferingId, submission, 77.77m, DraftFeedback);
        var published = await PublishOkAsync(world.Lecturer, OfferingId, submission);
        using var edit = await PatchGradeAsync(Director, OfferingId, submission, published, new { mark = 88.88m, feedback = FinalFeedback });
        edit.StatusCode.ShouldBe(HttpStatusCode.OK, await edit.Content.ReadAsStringAsync());

        // The audit rows DO hold the real values (the premise of the test).
        var rows = await QueryAsync(db => db.AuditLogs.Where(a => a.Action.StartsWith("grade.")).ToListAsync());
        rows.Count.ShouldBe(3);
        string.Concat(rows.Select(r => r.OldValues + r.NewValues)).ShouldContain("88.88");
        string.Concat(rows.Select(r => r.OldValues + r.NewValues)).ShouldContain("77.77");

        var (admin, adminId) = await NewAdminAsync("sysadmin.reader@example.edu");
        using var _ = admin;
        var around = $"from={Iso(Factory.Clock.UtcNow.AddDays(-1))}&to={Iso(Factory.Clock.UtcNow.AddHours(1))}";
        var urls = new List<string>
        {
            $"/api/admin/security/audit-logs?{around}&pageSize=100",
            $"/api/admin/security/audit-logs?{around}&pageSize=100&entityType=grade",
            $"/api/admin/security/audit-logs?{around}&pageSize=100&action=grade.update",
            $"/api/admin/security/audit-logs?{around}&pageSize=100&action=grade.publish",
            $"/api/admin/security/audit-logs?{around}&pageSize=100&userId={DirectorId}",
            $"/api/admin/security/incidents?{around}&pageSize=100",
            $"/api/admin/security/login-attempts?{around}&pageSize=100",
            $"/api/admin/reports/access?{around}&pageSize=100",
            $"/api/admin/reports/access.csv?{around}",
        };
        foreach (var user in new[] { world.TaId, world.LecturerId, DirectorId, world.StudentId, adminId })
        {
            urls.Add($"/api/admin/reports/access?{around}&userId={user}");
            urls.Add($"/api/admin/reports/access.csv?{around}&userId={user}");
            urls.Add($"/api/admin/security/audit-logs?{around}&userId={user}&pageSize=100");
        }

        foreach (var url in urls)
        {
            using var response = await admin.GetAsync(url);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, url);
            var text = await response.Content.ReadAsStringAsync();
            foreach (var leak in new[] { "77.77", "88.88", "ZZZ-leak", DraftFeedback, FinalFeedback })
            {
                text.ShouldNotContain(leak, Case.Sensitive, url);
            }
        }

        // The grade actions themselves ARE visible, with the record id and no values.
        using var listed = await admin.GetAsync($"/api/admin/security/audit-logs?{around}&pageSize=100&entityType=grade");
        var page = await ApiClient.ReadAsync(listed);
        page.GetProperty("totalCount").GetInt32().ShouldBe(3);
        foreach (var item in page.GetProperty("items").EnumerateArray())
        {
            item.GetProperty("action").GetString()!.ShouldStartWith("grade.");
            item.GetProperty("entityId").GetString().ShouldNotBeNullOrEmpty();
            item.GetProperty("oldValues").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
            item.GetProperty("newValues").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);
        }

        // The CD's access report line counts the edit as a privileged action but carries no value.
        var report = await ApiClient.ReadAsync(await admin.GetAsync($"/api/admin/reports/access?{around}&userId={DirectorId}"));
        report.GetProperty("items")[0].GetProperty("privilegedActions").GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("action").GetString()).ShouldContain(AuditActions.GradeUpdate);
    }

    private static string Iso(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
}
