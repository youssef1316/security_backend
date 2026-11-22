using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Features.Security;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// System Admin: the access report (who has which role on which offering, and what each user did). JSON (paged by user) and CSV
/// (flat, at most 50,000 rows). No grade values and no course content. Every call writes a <c>report.view</c> / <c>report.export</c> audit row.
/// </summary>
[ApiController]
[Route("api/admin/reports")]
[Authorize(Policy = Policies.SystemAdmin)]
public sealed class AdminReportsController(AccessReportService reports) : ControllerBase
{
    [HttpGet("access")]
    public async Task<IActionResult> Access([FromQuery] AccessReportQuery query, CancellationToken cancellationToken) =>
        (await reports.GetAsync(query, cancellationToken)).ToActionResult(this);

    /// <summary>
    /// The same data as one flat CSV: <c>attachment</c> (<c>access-report-YYYY-MM-DD.csv</c>), UTF-8 without BOM, CRLF lines, RFC 4180 quoting,
    /// and every text cell that starts with <c>= + - @</c>, a tab or a CR prefixed with an apostrophe (formula injection).
    /// </summary>
    [HttpGet("access.csv")]
    public async Task<IActionResult> AccessCsv([FromQuery] AccessExportQuery query, CancellationToken cancellationToken) =>
        (await reports.ExportCsvAsync(query, cancellationToken)).ToActionResult(this, file =>
            this.Attachment(new MemoryStream(Encoding.UTF8.GetBytes(file.Content)), "text/csv; charset=utf-8", file.FileName));
}
