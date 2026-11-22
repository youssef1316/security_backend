using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Security;

namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Read-only queries behind the access report (who has which role where, and what they did). Never returns audit
/// <c>old_values</c> / <c>new_values</c>, so no grade value can reach the report.
/// </summary>
public interface IAccessReportGateway
{
    /// <summary>One page of users with their roles, sessions, login attempts and privileged actions. Fails with 404 when <paramref name="userId"/> is unknown.</summary>
    Task<Result<AccessReportDto>> GetReportAsync(
        ReportWindow window, Guid? userId, int page, int pageSize, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The flat CSV rows. Fails with 404 for an unknown user and with 400 when the result would pass <paramref name="maxRows"/>.</summary>
    Task<Result<IReadOnlyList<AccessCsvRow>>> ListCsvRowsAsync(
        ReportWindow window, Guid? userId, int maxRows, DateTimeOffset now, CancellationToken cancellationToken);
}
