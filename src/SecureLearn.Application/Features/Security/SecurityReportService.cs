using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;

namespace SecureLearn.Application.Features.Security;

/// <summary>
/// System Admin use cases for the security reports: incidents, login attempts and the audit log. Read-only on the data, but
/// every read writes one <c>report.view</c> audit row (see <see cref="ReportAudit"/>), saved before the data is returned: if the
/// audit row cannot be stored, nothing is shown.
/// </summary>
public sealed class SecurityReportService(
    ISecurityReportGateway reports,
    IAuditLogger audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock)
{
    public async Task<Result<PagedResult<IncidentDto>>> ListIncidentsAsync(IncidentsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<PagedResult<IncidentDto>>.Fail(Errors.Unauthorized());
        }

        var window = ReportWindow.Resolve(query.From, query.To, clock.UtcNow);
        if (!window.IsSuccess)
        {
            return Result<PagedResult<IncidentDto>>.Fail(window.Error!);
        }

        var page = PagedResult<IncidentDto>.ClampPage(query.Page);
        var pageSize = PagedResult<IncidentDto>.ClampPageSize(query.PageSize);
        if ((long)page * pageSize > SecurityReportRules.MaxIncidentDepth)
        {
            return Result<PagedResult<IncidentDto>>.Fail(TooDeep());
        }

        var type = string.IsNullOrWhiteSpace(query.Type) ? null : query.Type.Trim();
        if (type is not null && !IncidentTypes.All.Contains(type, StringComparer.Ordinal))
        {
            return Result<PagedResult<IncidentDto>>.Fail(Errors.Validation(
                "report.type_invalid", "The incident type is not known.",
                new Dictionary<string, string[]>(StringComparer.Ordinal) { ["type"] = ["'Type' must be one of: " + string.Join(", ", IncidentTypes.All) + "."] }));
        }

        var ipText = query.Ip;
        var ip = ReportFilters.ParseIp(ipText);
        if (!string.IsNullOrWhiteSpace(ipText) && ip is null)
        {
            return Result<PagedResult<IncidentDto>>.Fail(InvalidIp());
        }

        var result = await reports.ListIncidentsAsync(new IncidentFilter(window.Value!, type, query.UserId, ip), page, pageSize, cancellationToken);

        audit.Add(ReportAudit.View(
            actorId, ReportAudit.Incidents, window.Value!, page, pageSize,
            ReportAudit.Used(("type", type), ("userId", query.UserId), ("ip", ipText)), query.UserId));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<PagedResult<IncidentDto>>.Ok(result);
    }

    public async Task<Result<PagedResult<LoginAttemptDto>>> ListLoginAttemptsAsync(LoginAttemptsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<PagedResult<LoginAttemptDto>>.Fail(Errors.Unauthorized());
        }

        var window = ReportWindow.Resolve(query.From, query.To, clock.UtcNow);
        if (!window.IsSuccess)
        {
            return Result<PagedResult<LoginAttemptDto>>.Fail(window.Error!);
        }

        var ip = ReportFilters.ParseIp(query.Ip);
        if (!string.IsNullOrWhiteSpace(query.Ip) && ip is null)
        {
            return Result<PagedResult<LoginAttemptDto>>.Fail(InvalidIp());
        }

        bool? succeeded = null;
        if (!string.IsNullOrWhiteSpace(query.Outcome))
        {
            var outcome = query.Outcome.Trim();
            if (string.Equals(outcome, LoginOutcomes.Success, StringComparison.OrdinalIgnoreCase))
            {
                succeeded = true;
            }
            else if (string.Equals(outcome, LoginOutcomes.Failure, StringComparison.OrdinalIgnoreCase))
            {
                succeeded = false;
            }
            else
            {
                return Result<PagedResult<LoginAttemptDto>>.Fail(Errors.Validation(
                    "report.outcome_invalid", "The outcome is not known.",
                    new Dictionary<string, string[]>(StringComparer.Ordinal) { ["outcome"] = ["'Outcome' must be 'success' or 'failure'."] }));
            }
        }

        var email = string.IsNullOrWhiteSpace(query.Email) ? null : query.Email.Trim();
        var page = PagedResult<LoginAttemptDto>.ClampPage(query.Page);
        var pageSize = PagedResult<LoginAttemptDto>.ClampPageSize(query.PageSize);
        var result = await reports.ListLoginAttemptsAsync(new LoginAttemptFilter(window.Value!, email, ip, succeeded), page, pageSize, cancellationToken);

        audit.Add(ReportAudit.View(
            actorId, ReportAudit.LoginAttempts, window.Value!, page, pageSize,
            ReportAudit.Used(("email", email), ("ip", query.Ip), ("outcome", succeeded)), null));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<PagedResult<LoginAttemptDto>>.Ok(result);
    }

    public async Task<Result<PagedResult<AuditLogEntryDto>>> ListAuditLogsAsync(AuditLogsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<PagedResult<AuditLogEntryDto>>.Fail(Errors.Unauthorized());
        }

        var window = ReportWindow.Resolve(query.From, query.To, clock.UtcNow);
        if (!window.IsSuccess)
        {
            return Result<PagedResult<AuditLogEntryDto>>.Fail(window.Error!);
        }

        var ip = ReportFilters.ParseIp(query.Ip);
        if (!string.IsNullOrWhiteSpace(query.Ip) && ip is null)
        {
            return Result<PagedResult<AuditLogEntryDto>>.Fail(InvalidIp());
        }

        var action = string.IsNullOrWhiteSpace(query.Action) ? null : query.Action.Trim();
        var entityType = string.IsNullOrWhiteSpace(query.EntityType) ? null : query.EntityType.Trim();
        var page = PagedResult<AuditLogEntryDto>.ClampPage(query.Page);
        var pageSize = PagedResult<AuditLogEntryDto>.ClampPageSize(query.PageSize);
        var result = await reports.ListAuditLogsAsync(new AuditLogFilter(window.Value!, action, query.UserId, entityType, ip), page, pageSize, cancellationToken);

        audit.Add(ReportAudit.View(
            actorId, ReportAudit.AuditLogs, window.Value!, page, pageSize,
            ReportAudit.Used(("action", action), ("userId", query.UserId), ("entityType", entityType), ("ip", query.Ip)), query.UserId));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<PagedResult<AuditLogEntryDto>>.Ok(result);
    }

    private static Error InvalidIp() =>
        Errors.Validation(
            "report.ip_invalid", "The IP address is not valid.",
            new Dictionary<string, string[]>(StringComparer.Ordinal) { ["ip"] = ["'Ip' must be an IPv4 or IPv6 address."] });

    private static Error TooDeep() =>
        Errors.Validation(
            "report.page_too_deep", "That page is too far down the list. Narrow the time window or add a filter.",
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["page"] = [$"'Page' times 'PageSize' may not be more than {SecurityReportRules.MaxIncidentDepth}."],
            });
}
