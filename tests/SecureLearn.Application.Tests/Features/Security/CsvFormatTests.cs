using System.Text;
using SecureLearn.Application.Features.Security;

namespace SecureLearn.Application.Tests.Features.Security;

public sealed class CsvFormatTests
{
    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+cmd|' /C calc'!A0", "'+cmd|' /C calc'!A0")]
    [InlineData("-2+3", "'-2+3")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\tindent", "'\tindent")]
    [InlineData("plain", "plain")]
    [InlineData("a=b", "a=b")]
    [InlineData("", "")]
    public void A_cell_that_could_run_as_a_formula_gets_a_leading_apostrophe(string value, string expected) =>
        CsvFormat.Cell(value).ShouldBe(expected);

    [Fact]
    public void A_carriage_return_start_is_escaped_and_then_quoted()
    {
        CsvFormat.Cell("\r=1").ShouldBe("\"'\r=1\"");
    }

    [Theory]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("line1\nline2", "\"line1\nline2\"")]
    [InlineData("=HYPERLINK(\"x\",\"y\")", "\"'=HYPERLINK(\"\"x\"\",\"\"y\"\")\"")]
    public void Commas_quotes_and_line_breaks_are_quoted_with_doubled_quotes(string value, string expected) =>
        CsvFormat.Cell(value).ShouldBe(expected);

    [Fact]
    public void Null_is_an_empty_cell_and_typed_cells_have_fixed_formats()
    {
        CsvFormat.Cell((string?)null).ShouldBe(string.Empty);
        CsvFormat.Cell((DateTimeOffset?)null).ShouldBe(string.Empty);
        CsvFormat.Cell(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(2))).ShouldBe("2026-01-02T01:04:05Z");
        CsvFormat.Cell((bool?)true).ShouldBe("true");
        CsvFormat.Cell((bool?)false).ShouldBe("false");
        CsvFormat.Cell(-5).ShouldBe("-5"); // numbers are not text: no apostrophe
    }

    [Fact]
    public void Lines_end_with_crlf()
    {
        var builder = new StringBuilder();

        CsvFormat.AppendLine(builder, "a", "b");
        CsvFormat.AppendLine(builder, "c");

        builder.ToString().ShouldBe("a,b\r\nc\r\n");
    }
}
