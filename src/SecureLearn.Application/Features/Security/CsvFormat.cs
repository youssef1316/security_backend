using System.Globalization;
using System.Text;

namespace SecureLearn.Application.Features.Security;

/// <summary>
/// CSV text rules: RFC 4180 quoting (a cell with a comma, quote, CR or LF is wrapped in quotes and quotes are doubled, lines end
/// with CRLF) and protection against spreadsheet formula injection: a text cell that starts with <c>=</c>, <c>+</c>, <c>-</c>,
/// <c>@</c>, a tab or a carriage return gets a leading apostrophe, so Excel and Sheets show it as text instead of running it.
/// </summary>
public static class CsvFormat
{
    private static readonly char[] FormulaStarts = ['=', '+', '-', '@', '\t', '\r'];

    /// <summary>One text cell, escaped. Null becomes an empty cell. Use this for EVERY cell that holds text from the database.</summary>
    public static string Cell(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var text = Array.IndexOf(FormulaStarts, value[0]) >= 0 ? "'" + value : value;
        if (text.AsSpan().IndexOfAny(['"', ',', '\r', '\n']) < 0)
        {
            return text;
        }

        return "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }

    public static string Cell(DateTimeOffset? value) =>
        value is { } at ? at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) : string.Empty;

    public static string Cell(bool? value) => value is { } flag ? (flag ? "true" : "false") : string.Empty;

    public static string Cell(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>Joins already escaped cells into one line ending with CRLF.</summary>
    public static void AppendLine(StringBuilder builder, params string[] cells)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AppendJoin(',', cells).Append("\r\n");
    }
}
