using System.Text;

namespace SecureLearn.Application.Features.Security;

/// <summary>Builds the access report CSV: a header line and one line per <see cref="AccessCsvRow"/>. No grade values exist in the rows.</summary>
internal static class AccessReportCsv
{
    private static readonly string[] Header =
    [
        "user_id", "email", "full_name", "is_active", "role", "scope", "course_code", "academic_year", "term", "offering_id",
        "valid_from", "valid_until", "is_current", "assigned_by_email", "sessions_in_window", "logins_succeeded", "logins_failed",
        "last_login_at", "privileged_actions", "access_denied",
    ];

    public static string Build(IReadOnlyList<AccessCsvRow> rows)
    {
        var builder = new StringBuilder(256 + rows.Count * 160);
        CsvFormat.AppendLine(builder, Header);
        foreach (var row in rows)
        {
            CsvFormat.AppendLine(
                builder,
                CsvFormat.Cell(row.UserId.ToString()),
                CsvFormat.Cell(row.Email),
                CsvFormat.Cell(row.FullName),
                CsvFormat.Cell(row.IsActive),
                CsvFormat.Cell(row.Role),
                CsvFormat.Cell(row.Scope),
                CsvFormat.Cell(row.CourseCode),
                CsvFormat.Cell(row.AcademicYear),
                CsvFormat.Cell(row.Term),
                CsvFormat.Cell(row.OfferingId?.ToString()),
                CsvFormat.Cell(row.ValidFrom),
                CsvFormat.Cell(row.ValidUntil),
                CsvFormat.Cell(row.IsCurrent),
                CsvFormat.Cell(row.AssignedByEmail),
                CsvFormat.Cell(row.Sessions),
                CsvFormat.Cell(row.LoginsSucceeded),
                CsvFormat.Cell(row.LoginsFailed),
                CsvFormat.Cell(row.LastLoginAt),
                CsvFormat.Cell(row.PrivilegedActions),
                CsvFormat.Cell(row.AccessDenied));
        }

        return builder.ToString();
    }
}
