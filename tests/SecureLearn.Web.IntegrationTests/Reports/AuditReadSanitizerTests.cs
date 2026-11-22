using SecureLearn.Infrastructure.Auditing;

namespace SecureLearn.Web.IntegrationTests.Reports;

/// <summary>The read-side cleaning of audit values (no database needed).</summary>
public sealed class AuditReadSanitizerTests
{
    [Theory]
    [InlineData("grade.create", null, true)]
    [InlineData("grade.update", "grade", true)]
    [InlineData("grade.publish", null, true)]
    [InlineData("anything", "grade", true)]
    [InlineData("user.update", "user", false)]
    [InlineData("regrade.note", "user", false)] // only the "grade." prefix counts for the action name
    public void Grade_rows_are_recognised_by_action_prefix_or_entity_type(string action, string? entityType, bool expected) =>
        AuditReadSanitizer.IsGradeRow(action, entityType).ShouldBe(expected);

    [Theory]
    [InlineData("mark")]
    [InlineData("Mark")]
    [InlineData("newMark")]
    [InlineData("feedback")]
    [InlineData("gradeStatus")]
    [InlineData("totalScore")]
    [InlineData("password")]
    [InlineData("sessionToken")]
    [InlineData("hash")]
    public void Hidden_names_are_dropped(string name) => AuditReadSanitizer.IsHiddenName(name).ShouldBeTrue();

    [Theory]
    [InlineData("fullName")]
    [InlineData("route")]
    [InlineData("reason")]
    [InlineData("status")]
    [InlineData("offeringId")]
    public void Ordinary_names_stay(string name) => AuditReadSanitizer.IsHiddenName(name).ShouldBeFalse();

    [Fact]
    public void Clean_removes_hidden_properties_at_every_depth_and_keeps_the_rest()
    {
        var cleaned = AuditReadSanitizer.Clean("""{"a":1,"mark":5,"o":{"Feedback":"x","b":[{"score":1,"c":2}]}}""");

        cleaned!.ToJsonString().ShouldBe("""{"a":1,"o":{"b":[{"c":2}]}}""");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("[1,2,3]")]
    [InlineData("\"text\"")]
    [InlineData("42")]
    public void Anything_that_is_not_a_json_object_shows_nothing(string? json) => AuditReadSanitizer.Clean(json).ShouldBeNull();
}
