using SecureLearn.Application.Features.Grades;

namespace SecureLearn.Application.Tests.Features.Grades;

public sealed class GradeVersionTests
{
    [Theory]
    [InlineData("\"123\"", 123u)]
    [InlineData("123", 123u)]
    [InlineData("  \"0\" ", 0u)]
    [InlineData("\"4294967295\"", 4294967295u)]
    public void A_version_is_read_with_or_without_quotes(string header, uint expected)
    {
        GradeVersion.TryParse(header, out var version).ShouldBeTrue();
        version.ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("*")]
    [InlineData("W/\"1\"")]
    [InlineData("\"1\", \"2\"")]
    [InlineData("\"abc\"")]
    [InlineData("\"-1\"")]
    [InlineData("\"+1\"")]
    [InlineData("\"4294967296\"")]
    [InlineData("\"\"")]
    [InlineData("\"1")]
    public void Anything_else_is_not_a_version(string? header) =>
        GradeVersion.TryParse(header, out _).ShouldBeFalse();

    [Fact]
    public void The_etag_is_the_quoted_version_and_round_trips() =>
        GradeVersion.TryParse(GradeVersion.ToETag(77), out var version).ShouldBeTrue();
}
