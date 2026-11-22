using System.Globalization;
using SecureLearn.Application.Common;

namespace SecureLearn.Application.Features.Security;

/// <summary>
/// The time window of a report: <c>From</c> inclusive, <c>To</c> exclusive, both UTC. <c>To</c> defaults to now and
/// <c>From</c> to 7 days before <c>To</c>; the window must be positive and at most 90 days (guide section 13.5). Text without an
/// offset (<c>2026-01-31</c>) is read as UTC, so the answer does not depend on the server's time zone.
/// </summary>
public sealed record ReportWindow(DateTimeOffset From, DateTimeOffset To)
{
    private static readonly string[] Formats =
    [
        "yyyy-MM-dd", "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mmK", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ssK",
        "yyyy-MM-ddTHH:mm:ss.FFFFFFFK", "yyyy-MM-ddTHH:mm:ss.FFFFFFF",
    ];

    public static Result<ReportWindow> Resolve(string? from, string? to, DateTimeOffset now)
    {
        DateTimeOffset end = now;
        if (!string.IsNullOrWhiteSpace(to) && !TryParse(to, out end))
        {
            return Invalid("to", "'To' must be an ISO 8601 date or date-time, for example 2026-01-31 or 2026-01-31T12:00:00Z.");
        }

        DateTimeOffset start = end - SecurityReportRules.DefaultWindow;
        if (!string.IsNullOrWhiteSpace(from) && !TryParse(from, out start))
        {
            return Invalid("from", "'From' must be an ISO 8601 date or date-time, for example 2026-01-01 or 2026-01-01T00:00:00Z.");
        }

        if (start >= end)
        {
            return Invalid("from", "'From' must be earlier than 'To'.");
        }

        if (end - start > SecurityReportRules.MaxWindow)
        {
            return Invalid("from", "The time window may not be longer than 90 days.");
        }

        return Result<ReportWindow>.Ok(new ReportWindow(start, end));
    }

    private static bool TryParse(string text, out DateTimeOffset value)
    {
        value = default;
        var trimmed = text.Trim();
        if (trimmed.Length is 0 or > 40 || trimmed.Any(char.IsControl))
        {
            return false;
        }

        return DateTimeOffset.TryParseExact(
            trimmed, Formats, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out value);
    }

    private static Result<ReportWindow> Invalid(string field, string message) =>
        Result<ReportWindow>.Fail(Errors.Validation(
            "report.window_invalid", message,
            new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = [message] }));
}
