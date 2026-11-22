using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Features.Security;

/// <summary>
/// The audit row written whenever a System Admin reads or exports a report. It records WHICH report, the time window, the paging
/// and the NAMES of the filters that were used. It does not record typed filter values such as an email or an IP address (they
/// are personal data and are not needed to know that the report was read); the only value kept is a user id, because the
/// question "whose access was looked at" is the point of the record.
/// </summary>
internal static class ReportAudit
{
    public const string Incidents = "security_incidents";
    public const string LoginAttempts = "security_login_attempts";
    public const string AuditLogs = "security_audit_logs";
    public const string Access = "access_report";

    public static AuditEntry View(
        Guid actorId, string report, ReportWindow window, int page, int pageSize, IEnumerable<string> usedFilters, Guid? userId) =>
        Build(AuditActions.ReportView, actorId, report, window, page, pageSize, usedFilters, userId);

    public static AuditEntry Export(Guid actorId, string report, ReportWindow window, IEnumerable<string> usedFilters, Guid? userId) =>
        Build(AuditActions.ReportExport, actorId, report, window, null, null, usedFilters, userId);

    /// <summary>The names of the filters that have a value, in a stable order.</summary>
    public static string[] Used(params (string Name, object? Value)[] filters) =>
        filters.Where(f => f.Value is not null && !(f.Value is string text && string.IsNullOrWhiteSpace(text)))
            .Select(f => f.Name).ToArray();

    private static AuditEntry Build(
        string action, Guid actorId, string report, ReportWindow window, int? page, int? pageSize, IEnumerable<string> usedFilters, Guid? userId)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["from"] = window.From,
            ["to"] = window.To,
            ["filters"] = usedFilters.ToArray(),
        };
        if (page is not null)
        {
            values["page"] = page;
            values["pageSize"] = pageSize;
        }

        if (userId is not null)
        {
            values["userId"] = userId;
        }

        return new AuditEntry(action, actorId, "report", report, values);
    }
}
