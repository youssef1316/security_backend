using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Features.Security;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// System Admin: the security reports (incidents, login attempts, audit log). Read-only. Role policy <c>SystemAdmin</c> on the whole
/// controller; every list needs a time window of at most 90 days (<c>from</c> inclusive, <c>to</c> exclusive; default: the last 7 days),
/// is paged and newest first. Every call writes a <c>report.view</c> audit row.
/// </summary>
[ApiController]
[Route("api/admin/security")]
[Authorize(Policy = Policies.SystemAdmin)]
public sealed class AdminSecurityController(SecurityReportService reports) : ControllerBase
{
    /// <summary>Failed-login bursts (more than 10 in 15 minutes per IP or email), lockouts, access denials, upload rejections, unusual session IPs.</summary>
    [HttpGet("incidents")]
    public async Task<IActionResult> Incidents([FromQuery] IncidentsQuery query, CancellationToken cancellationToken) =>
        (await reports.ListIncidentsAsync(query, cancellationToken)).ToActionResult(this);

    [HttpGet("login-attempts")]
    public async Task<IActionResult> LoginAttempts([FromQuery] LoginAttemptsQuery query, CancellationToken cancellationToken) =>
        (await reports.ListLoginAttemptsAsync(query, cancellationToken)).ToActionResult(this);

    /// <summary>The audit log. Grade rows show action and record id only; secret and grade-like properties are removed from the values.</summary>
    [HttpGet("audit-logs")]
    public async Task<IActionResult> AuditLogs([FromQuery] AuditLogsQuery query, CancellationToken cancellationToken) =>
        (await reports.ListAuditLogsAsync(query, cancellationToken)).ToActionResult(this);
}
