using System.Net;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Security;

namespace SecureLearn.Application.Abstractions;

/// <summary>Filters of the incident list; the window is already checked, the strings already cleaned.</summary>
public sealed record IncidentFilter(ReportWindow Window, string? Type, Guid? UserId, IPAddress? Ip);

public sealed record LoginAttemptFilter(ReportWindow Window, string? Email, IPAddress? Ip, bool? Succeeded);

public sealed record AuditLogFilter(ReportWindow Window, string? Action, Guid? UserId, string? EntityType, IPAddress? Ip);

/// <summary>
/// Read-only queries behind the System Admin security reports (incidents, login attempts, audit log). Every list is newest first
/// with a fixed tie-break, inside one bounded time window. Implemented in Infrastructure with parameterised queries only.
/// </summary>
public interface ISecurityReportGateway
{
    Task<PagedResult<IncidentDto>> ListIncidentsAsync(IncidentFilter filter, int page, int pageSize, CancellationToken cancellationToken);

    Task<PagedResult<LoginAttemptDto>> ListLoginAttemptsAsync(LoginAttemptFilter filter, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Audit rows with cleaned values (no grade values, no secrets).</summary>
    Task<PagedResult<AuditLogEntryDto>> ListAuditLogsAsync(AuditLogFilter filter, int page, int pageSize, CancellationToken cancellationToken);
}
