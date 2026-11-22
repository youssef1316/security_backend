using System.Text.Json;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Reports;

/// <summary>GET /api/admin/security/audit-logs: filters, order, and what happens to the stored old / new values.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class AuditLogReportTests(TestDatabaseFixture database) : ReportTestBase(database)
{
    private const string LeakyOld = """{"fullName":"Old Name","mark":41.5,"feedback":"old leaky words","passwordNote":"x"}""";
    private const string LeakyNew = """{"fullName":"New Name","mark":99.5,"Feedback":"new leaky words","nested":{"Grade":7,"keep":"yes"},"list":[{"scoreTotal":3,"fine":1}],"tokenCount":3}""";

    [DbFact]
    public async Task Filters_by_action_user_entity_type_and_ip_and_resolves_the_user_email()
    {
        var person = await TestAccounts.CreateAsync(Factory, "audited.person@example.edu", TestAccounts.StrongPassword, "Audited", true);
        await SeedAsync(
            Audit(AuditActions.UserUpdate, Now.AddHours(-5), person, "user", person.ToString(), ip: IpA, correlationId: "corr-1"),
            Audit(AuditActions.RoleAssign, Now.AddHours(-4), AdminId, "user", person.ToString(), ip: IpB),
            Audit(AuditActions.MaterialUpload, Now.AddHours(-3), person, "material", Guid.NewGuid().ToString(), ip: IpA),
            Audit(AuditActions.UserUpdate, Now.AddDays(-3), person, "user", person.ToString()));

        var around = Around();
        var byAction = await OkJsonAsync($"/api/admin/security/audit-logs?{around}&action=user.update");
        byAction.GetProperty("totalCount").GetInt32().ShouldBe(1);
        var row = byAction.GetProperty("items")[0];
        row.GetProperty("userId").GetGuid().ShouldBe(person);
        row.GetProperty("userEmail").GetString().ShouldBe("audited.person@example.edu");
        row.GetProperty("entityType").GetString().ShouldBe("user");
        row.GetProperty("entityId").GetString().ShouldBe(person.ToString());
        row.GetProperty("ipAddress").GetString().ShouldBe(IpA.ToString());
        row.GetProperty("correlationId").GetString().ShouldBe("corr-1");

        var byUser = await OkJsonAsync($"/api/admin/security/audit-logs?{around}&userId={person}&pageSize=100");
        Strings(byUser, "action").ShouldBe([AuditActions.MaterialUpload, AuditActions.UserUpdate]); // newest first

        (await OkJsonAsync($"/api/admin/security/audit-logs?{around}&entityType=material")).GetProperty("totalCount").GetInt32().ShouldBe(1);
        (await OkJsonAsync($"/api/admin/security/audit-logs?{around}&ip={IpA}")).GetProperty("totalCount").GetInt32().ShouldBe(2);
        (await OkJsonAsync($"/api/admin/security/audit-logs?{around}&action=user.update&userId={AdminId}")).GetProperty("totalCount").GetInt32().ShouldBe(0);

        // The 3-day-old row is outside "around" but inside a wider window.
        var wide = await OkJsonAsync($"/api/admin/security/audit-logs?from={Iso(Now.AddDays(-4))}&to={Iso(Now.AddHours(1))}&action=user.update");
        wide.GetProperty("totalCount").GetInt32().ShouldBe(2);
    }

    [DbFact]
    public async Task Values_never_show_grade_properties_secrets_or_any_value_of_a_grade_row()
    {
        var teacher = await TestAccounts.CreateAsync(Factory, "teacher.x@example.edu", TestAccounts.StrongPassword, "Teacher", true);
        await SeedAsync(
            Audit(AuditActions.UserUpdate, Now.AddHours(-3), AdminId, "user", teacher.ToString(), LeakyOld, LeakyNew),
            Audit(AuditActions.GradeUpdate, Now.AddHours(-2), teacher, "grade", "grade-1", LeakyOld, LeakyNew),
            Audit(AuditActions.GradePublish, Now.AddHours(-1), teacher, "grade", "grade-2", LeakyOld, LeakyNew),
            // A grade-looking row that has another action name but the entity type "grade" is cut as well.
            Audit("custom.regrade", Now.AddMinutes(-50), teacher, "grade", "grade-3", LeakyOld, LeakyNew));

        var page = await OkJsonAsync($"/api/admin/security/audit-logs?{Around()}&pageSize=100");
        var text = page.GetRawText();
        foreach (var leak in new[] { "41.5", "99.5", "leaky", "Feedback", "feedback", "Grade", "scoreTotal", "tokenCount", "passwordNote" })
        {
            text.ShouldNotContain(leak, Case.Sensitive);
        }

        // The ordinary row keeps its harmless fields, cleaned at every depth.
        var update = page.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("action").GetString() == AuditActions.UserUpdate);
        update.GetProperty("newValues").GetProperty("fullName").GetString().ShouldBe("New Name");
        update.GetProperty("oldValues").GetProperty("fullName").GetString().ShouldBe("Old Name");
        update.GetProperty("newValues").GetProperty("nested").GetProperty("keep").GetString().ShouldBe("yes");
        update.GetProperty("newValues").GetProperty("list")[0].GetProperty("fine").GetInt32().ShouldBe(1);
        update.GetProperty("newValues").TryGetProperty("mark", out _).ShouldBeFalse();
        update.GetProperty("newValues").GetProperty("nested").TryGetProperty("Grade", out _).ShouldBeFalse();

        // Grade rows: the action and the record id stay, the values are null.
        foreach (var (action, entityId) in new[] { (AuditActions.GradeUpdate, "grade-1"), (AuditActions.GradePublish, "grade-2"), ("custom.regrade", "grade-3") })
        {
            var grade = page.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("action").GetString() == action);
            grade.GetProperty("entityId").GetString().ShouldBe(entityId);
            grade.GetProperty("oldValues").ValueKind.ShouldBe(JsonValueKind.Null);
            grade.GetProperty("newValues").ValueKind.ShouldBe(JsonValueKind.Null);
        }
    }

    [DbFact]
    public async Task Paging_is_stable_when_rows_share_a_timestamp()
    {
        var instant = Now.AddHours(-2);
        await SeedAsync(Enumerable.Range(0, 7).Select(i => (object)Audit("test.tie", instant, AdminId, "x", i.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToArray());

        var whole = await OkJsonAsync($"/api/admin/security/audit-logs?{Around()}&action=test.tie&pageSize=100");
        var ids = whole.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt64()).ToArray();
        ids.ShouldBe(ids.OrderByDescending(i => i).ToArray());

        var pieced = new List<long>();
        for (var page = 1; page <= 3; page++)
        {
            var piece = await OkJsonAsync($"/api/admin/security/audit-logs?{Around()}&action=test.tie&pageSize=3&page={page}");
            piece.GetProperty("totalCount").GetInt32().ShouldBe(7);
            pieced.AddRange(piece.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetInt64()));
        }

        pieced.ShouldBe(ids);
    }
}
