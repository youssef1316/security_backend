using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;

namespace SecureLearn.Application.Features.Security;

/// <summary>
/// System Admin use cases for the access report (JSON and CSV). Each call writes one audit row (<c>report.view</c> or
/// <c>report.export</c>) before any data is returned. The report holds roles, sessions, login attempts and the NAMES of privileged
/// actions only: no course content, no submission files and no grade values (the System Admin has no academic access).
/// </summary>
public sealed class AccessReportService(
    IAccessReportGateway reports,
    IAuditLogger audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock)
{
    public async Task<Result<AccessReportDto>> GetAsync(AccessReportQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<AccessReportDto>.Fail(Errors.Unauthorized());
        }

        var now = clock.UtcNow;
        var window = ReportWindow.Resolve(query.From, query.To, now);
        if (!window.IsSuccess)
        {
            return Result<AccessReportDto>.Fail(window.Error!);
        }

        var page = PagedResult<AccessReportUserDto>.ClampPage(query.Page);
        var pageSize = PagedResult<AccessReportUserDto>.ClampPageSize(query.PageSize);
        var report = await reports.GetReportAsync(window.Value!, query.UserId, page, pageSize, now, cancellationToken);
        if (!report.IsSuccess)
        {
            return report;
        }

        audit.Add(ReportAudit.View(
            actorId, ReportAudit.Access, window.Value!, page, pageSize, ReportAudit.Used(("userId", query.UserId)), query.UserId));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return report;
    }

    public async Task<Result<AccessCsvFile>> ExportCsvAsync(AccessExportQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<AccessCsvFile>.Fail(Errors.Unauthorized());
        }

        var now = clock.UtcNow;
        var window = ReportWindow.Resolve(query.From, query.To, now);
        if (!window.IsSuccess)
        {
            return Result<AccessCsvFile>.Fail(window.Error!);
        }

        var rows = await reports.ListCsvRowsAsync(window.Value!, query.UserId, SecurityReportRules.MaxCsvRows, now, cancellationToken);
        if (!rows.IsSuccess)
        {
            return Result<AccessCsvFile>.Fail(rows.Error!);
        }

        audit.Add(ReportAudit.Export(actorId, ReportAudit.Access, window.Value!, ReportAudit.Used(("userId", query.UserId)), query.UserId));
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var fileName = $"access-report-{now.UtcDateTime:yyyy-MM-dd}.csv";
        return Result<AccessCsvFile>.Ok(new AccessCsvFile(fileName, AccessReportCsv.Build(rows.Value!)));
    }
}
