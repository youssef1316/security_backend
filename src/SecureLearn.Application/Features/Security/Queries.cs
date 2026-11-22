namespace SecureLearn.Application.Features.Security;

/// <summary>
/// Query string of <c>GET /api/admin/security/incidents</c>. <c>from</c> (inclusive) and <c>to</c> (exclusive) are ISO 8601
/// (UTC when no offset is given); the window is at most 90 days. <c>type</c> is one of <see cref="IncidentTypes"/>.
/// </summary>
public sealed record IncidentsQuery(
    string? From = null, string? To = null, string? Type = null, Guid? UserId = null, string? Ip = null, int Page = 1, int PageSize = 20);

/// <summary>Query string of <c>GET /api/admin/security/login-attempts</c>. <c>email</c> is a "contains" match; <c>outcome</c> is <c>success</c> or <c>failure</c>.</summary>
public sealed record LoginAttemptsQuery(
    string? From = null, string? To = null, string? Email = null, string? Ip = null, string? Outcome = null, int Page = 1, int PageSize = 20);

/// <summary>Query string of <c>GET /api/admin/security/audit-logs</c>. <c>action</c> and <c>entityType</c> are exact matches.</summary>
public sealed record AuditLogsQuery(
    string? From = null, string? To = null, string? Action = null, Guid? UserId = null, string? EntityType = null, string? Ip = null,
    int Page = 1, int PageSize = 20);

/// <summary>Query string of <c>GET /api/admin/reports/access</c>: one page of users (all users, or only <c>userId</c>).</summary>
public sealed record AccessReportQuery(string? From = null, string? To = null, Guid? UserId = null, int Page = 1, int PageSize = 20);

/// <summary>Query string of <c>GET /api/admin/reports/access.csv</c> (no paging: the whole result, capped).</summary>
public sealed record AccessExportQuery(string? From = null, string? To = null, Guid? UserId = null);
