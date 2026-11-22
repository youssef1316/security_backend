using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.IntegrationTests.Content;

public sealed class ContentDispositionHeaderTests
{
    [Theory]
    [InlineData("report.pdf", "attachment; filename=\"report.pdf\"; filename*=UTF-8''report.pdf")]
    [InlineData("Week 1 notes.pdf", "attachment; filename=\"Week 1 notes.pdf\"; filename*=UTF-8''Week%201%20notes.pdf")]
    [InlineData("Résumé.txt", "attachment; filename=\"R_sum_.txt\"; filename*=UTF-8''R%C3%A9sum%C3%A9.txt")]
    [InlineData("世界.pdf", "attachment; filename=\"__.pdf\"; filename*=UTF-8''%E4%B8%96%E7%95%8C.pdf")]
    [InlineData("it's (a) \"test\"*.pdf", "attachment; filename=\"it_s _a_ _test__.pdf\"; filename*=UTF-8''it%27s%20%28a%29%20%22test%22%2A.pdf")]
    public void The_value_has_an_ascii_fallback_and_a_percent_encoded_utf8_name(string name, string expected) =>
        ContentDispositionHeader.Attachment(name).ShouldBe(expected);

    [Fact]
    public void Header_breaking_characters_can_never_get_through()
    {
        var value = ContentDispositionHeader.Attachment("a\r\nSet-Cookie: x=1\";\\.pdf");

        value.ShouldNotContain("\r");
        value.ShouldNotContain("\n");
        value.Split('"').Length.ShouldBe(3); // exactly one quoted string: no quote escaped from the fallback
        value.ShouldNotContain("\\");
    }
}
