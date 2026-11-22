using System.Text.Json;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Auditing;

namespace SecureLearn.Web.IntegrationTests.Security;

/// <summary>No database: the redactor and the "changed fields only" rule.</summary>
public sealed class AuditValuesTests
{
    private static Dictionary<string, object?> Map(params (string Key, object? Value)[] pairs) =>
        pairs.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

    private static JsonElement Parse(string? json) => JsonDocument.Parse(json!).RootElement;

    // ---------- changed fields only ----------

    [Fact]
    public void An_update_keeps_only_the_fields_that_changed_on_both_sides()
    {
        var (oldJson, newJson) = AuditValues.Build(
            Map(("status", GradeStatus.Draft), ("mark", 50), ("feedback", "ok")),
            Map(("status", GradeStatus.Published), ("mark", 50), ("feedback", "ok")));

        Parse(oldJson).EnumerateObject().Select(p => p.Name).ShouldBe(["status"]);
        Parse(newJson).EnumerateObject().Select(p => p.Name).ShouldBe(["status"]);
        Parse(oldJson).GetProperty("status").GetString().ShouldBe("Draft");
        Parse(newJson).GetProperty("status").GetString().ShouldBe("Published");
    }

    [Fact]
    public void An_update_that_changes_nothing_stores_no_values()
    {
        var (oldJson, newJson) = AuditValues.Build(Map(("mark", 50)), Map(("mark", 50)));

        oldJson.ShouldBeNull();
        newJson.ShouldBeNull();
    }

    [Fact]
    public void A_create_stores_every_new_field_and_no_old_values()
    {
        var (oldJson, newJson) = AuditValues.Build(null, Map(("title", "Week 1"), ("mark", 10)));

        oldJson.ShouldBeNull();
        Parse(newJson).GetProperty("title").GetString().ShouldBe("Week 1");
        Parse(newJson).GetProperty("mark").GetInt32().ShouldBe(10);
    }

    [Fact]
    public void A_delete_stores_every_old_field_and_no_new_values()
    {
        var (oldJson, newJson) = AuditValues.Build(Map(("title", "Week 1")), null);

        newJson.ShouldBeNull();
        Parse(oldJson).GetProperty("title").GetString().ShouldBe("Week 1");
    }

    [Fact]
    public void A_field_that_exists_on_only_one_side_counts_as_changed()
    {
        var (oldJson, newJson) = AuditValues.Build(Map(("a", 1)), Map(("a", 1), ("b", 2)));

        oldJson.ShouldBeNull();
        Parse(newJson).EnumerateObject().Select(p => p.Name).ShouldBe(["b"]);
    }

    [Fact]
    public void Changing_a_value_to_null_and_back_is_seen_as_a_change()
    {
        var (oldJson, newJson) = AuditValues.Build(Map(("feedback", "x")), Map(("feedback", null)));

        Parse(oldJson).GetProperty("feedback").GetString().ShouldBe("x");
        Parse(newJson).GetProperty("feedback").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public void Nested_values_are_compared_deeply()
    {
        var (oldJson, newJson) = AuditValues.Build(
            Map(("scores", (int[])[1, 2, 3]), ("same", new { a = 1 })),
            Map(("scores", (int[])[1, 2, 4]), ("same", new { a = 1 })));

        Parse(oldJson).EnumerateObject().Select(p => p.Name).ShouldBe(["scores"]);
        Parse(newJson).GetProperty("scores")[2].GetInt32().ShouldBe(4);
    }

    // ---------- redaction ----------

    [Theory]
    [InlineData("password")]
    [InlineData("Password")]
    [InlineData("newPassword")]
    [InlineData("current_password")]
    [InlineData("passwordHash")]
    [InlineData("PasswordHash")]
    [InlineData("accessToken")]
    [InlineData("refresh-token")]
    [InlineData("activationToken")]
    [InlineData("securityStamp")]
    [InlineData("SecurityStamp")]
    [InlineData("clientSecret")]
    [InlineData("ticketKeyHash")]
    [InlineData("sessionCookie")]
    [InlineData("apiKey")]
    [InlineData("connectionString")]
    public void Secret_looking_names_are_dropped_on_both_sides(string name)
    {
        var (oldJson, newJson) = AuditValues.Build(
            Map((name, "old-secret-value"), ("note", "a")),
            Map((name, "new-secret-value"), ("note", "b")));

        (oldJson + newJson).ShouldNotContain("secret-value");
        (oldJson + newJson).ShouldNotContain(name);
        Parse(newJson).GetProperty("note").GetString().ShouldBe("b");
    }

    [Fact]
    public void Secrets_inside_nested_objects_and_lists_are_dropped_too()
    {
        var (_, built) = AuditValues.Build(null, Map(
            ("user", new { name = "Sam", passwordHash = "AQAAAAEAACcQ", nested = new { token = "t0k3n", ok = 1 } }),
            ("list", new object[] { new { Secret = "s3cr3t", fine = true } })));

        var newJson = built!;
        newJson.ShouldNotContain("AQAAAAEAACcQ");
        newJson.ShouldNotContain("t0k3n");
        newJson.ShouldNotContain("s3cr3t");
        Parse(newJson).GetProperty("user").GetProperty("name").GetString().ShouldBe("Sam");
        Parse(newJson).GetProperty("user").GetProperty("nested").GetProperty("ok").GetInt32().ShouldBe(1);
        Parse(newJson).GetProperty("list")[0].GetProperty("fine").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public void A_change_that_only_touches_a_secret_leaves_nothing_to_store()
    {
        var (oldJson, newJson) = AuditValues.Build(Map(("passwordHash", "a")), Map(("passwordHash", "b")));

        oldJson.ShouldBeNull();
        newJson.ShouldBeNull();
    }

    [Fact]
    public void Names_that_merely_look_harmless_are_kept()
    {
        var (_, newJson) = AuditValues.Build(null, Map(("sha256", "abc"), ("markValue", 5), ("status", "x")));

        Parse(newJson).EnumerateObject().Select(p => p.Name).ShouldBe(["sha256", "markValue", "status"], ignoreOrder: true);
    }

    [Fact]
    public void Very_long_texts_are_cut()
    {
        var (_, newJson) = AuditValues.Build(null, Map(("feedback", new string('x', 5000))));

        Parse(newJson).GetProperty("feedback").GetString()!.Length.ShouldBe(2000);
    }
}
