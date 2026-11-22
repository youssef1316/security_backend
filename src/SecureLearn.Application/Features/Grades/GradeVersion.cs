using System.Globalization;

namespace SecureLearn.Application.Features.Grades;

/// <summary>
/// The ETag of a grade is its row version (PostgreSQL <c>xmin</c>, which changes on every update) in quotes: <c>"123"</c>.
/// A client reads it from a grade and sends it back as <c>If-Match</c>; a stale value means somebody else saved first (409).
/// Weak validators (<c>W/"1"</c>) and <c>*</c> are not accepted: the edit must name the exact version it was based on.
/// </summary>
public static class GradeVersion
{
    public static string ToETag(uint version) => string.Create(CultureInfo.InvariantCulture, $"\"{version}\"");

    public static bool TryParse(string? headerValue, out uint version)
    {
        version = 0;
        var text = headerValue?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        if (text.Length >= 2 && text[0] == '"' && text[^1] == '"')
        {
            text = text[1..^1];
        }

        return text.Length is > 0 and <= 10 && text.All(char.IsAsciiDigit)
            && uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version);
    }
}
