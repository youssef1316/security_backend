using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Security;
using SecureLearn.Domain.Constants;
using SecureLearn.Infrastructure.Auditing;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Reports;

/// <summary>
/// The System Admin's security reports (S11): login attempts, the audit log and the incident list. Read-only, every query
/// parameterised (LINQ, or interpolated <c>SqlQuery</c> where a window function is needed), and every one inside a bounded time
/// window that uses the S2 indexes (<c>audit_logs(occurred_at)</c>, <c>(action, occurred_at)</c>, <c>(user_id)</c>,
/// <c>login_attempts(attempted_at)</c>, <c>(normalized_email, attempted_at)</c>, <c>(ip_address, attempted_at)</c>).
/// Order is always newest first with the row id as the tie-break, so paging is stable.
/// </summary>
internal sealed class SecurityReportGateway(AppDbContext db) : ISecurityReportGateway
{
    private const string LockedOutReason = "locked_out";
    private const int DetailMaxLength = 200;

    // ---------- login attempts ----------

    public async Task<PagedResult<LoginAttemptDto>> ListLoginAttemptsAsync(
        LoginAttemptFilter filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        var from = filter.Window.From;
        var to = filter.Window.To;
        var query = db.LoginAttempts.AsNoTracking().Where(a => a.AttemptedAt >= from && a.AttemptedAt < to);

        if (filter.Email is not null)
        {
            // Emails are stored upper-case; user text only ever travels as a parameter and % _ \ are matched literally.
            var pattern = $"%{LikePattern.Escape(filter.Email.ToUpperInvariant())}%";
            query = query.Where(a => EF.Functions.Like(a.NormalizedEmail, pattern, "\\"));
        }

        if (filter.Ip is { } ip)
        {
            query = query.Where(a => a.IpAddress == ip);
        }

        if (filter.Succeeded is { } succeeded)
        {
            query = query.Where(a => a.Succeeded == succeeded);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(a => a.AttemptedAt).ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(a => new { a.Id, a.AttemptedAt, a.NormalizedEmail, a.IpAddress, a.Succeeded, a.FailureReason })
            .ToListAsync(cancellationToken);

        var emails = rows.Select(r => r.NormalizedEmail).Distinct(StringComparer.Ordinal).ToList();
        var known = await db.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => emails.Contains(u.NormalizedEmail!))
            .Select(u => new { u.Id, u.NormalizedEmail })
            .ToListAsync(cancellationToken);
        var userByEmail = known.ToDictionary(u => u.NormalizedEmail!, u => u.Id, StringComparer.Ordinal);

        var items = rows.Select(r => new LoginAttemptDto(
            r.Id, r.AttemptedAt, r.NormalizedEmail,
            userByEmail.TryGetValue(r.NormalizedEmail, out var userId) ? userId : null,
            r.IpAddress?.ToString(), r.Succeeded, r.FailureReason)).ToList();
        return new PagedResult<LoginAttemptDto>(items, page, pageSize, total);
    }

    // ---------- audit log ----------

    public async Task<PagedResult<AuditLogEntryDto>> ListAuditLogsAsync(
        AuditLogFilter filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        var from = filter.Window.From;
        var to = filter.Window.To;
        var query = db.AuditLogs.AsNoTracking().Where(a => a.OccurredAt >= from && a.OccurredAt < to);

        if (filter.Action is { } action)
        {
            query = query.Where(a => a.Action == action);
        }

        if (filter.UserId is { } userFilter)
        {
            query = query.Where(a => a.UserId == userFilter);
        }

        if (filter.EntityType is { } entityType)
        {
            query = query.Where(a => a.EntityType == entityType);
        }

        if (filter.Ip is { } ip)
        {
            query = query.Where(a => a.IpAddress == ip);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(a => new
            {
                a.Id,
                a.OccurredAt,
                a.UserId,
                a.Action,
                a.EntityType,
                a.EntityId,
                a.IpAddress,
                a.CorrelationId,
                // Grade rows hold old and new marks and feedback: their value columns never leave the database (guide 13.6).
                OldValues = a.Action.StartsWith(AuditReadSanitizer.GradeActionPrefix) || a.EntityType == AuditReadSanitizer.GradeEntityType
                    ? null : a.OldValues,
                NewValues = a.Action.StartsWith(AuditReadSanitizer.GradeActionPrefix) || a.EntityType == AuditReadSanitizer.GradeEntityType
                    ? null : a.NewValues,
            })
            .ToListAsync(cancellationToken);

        var userIds = rows.Where(r => r.UserId != null).Select(r => r.UserId!.Value).Distinct().ToList();
        var emails = await db.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Email })
            .ToDictionaryAsync(u => u.Id, u => u.Email, cancellationToken);

        var items = rows.Select(r => new AuditLogEntryDto(
            r.Id, r.OccurredAt, r.UserId,
            r.UserId is { } id && emails.TryGetValue(id, out var email) ? email : null,
            r.Action, r.EntityType, r.EntityId, r.IpAddress?.ToString(), r.CorrelationId,
            // The second line of defence: even if a row slipped through the query above, grade rows show no values.
            AuditReadSanitizer.IsGradeRow(r.Action, r.EntityType) ? null : AuditReadSanitizer.Clean(r.OldValues),
            AuditReadSanitizer.IsGradeRow(r.Action, r.EntityType) ? null : AuditReadSanitizer.Clean(r.NewValues))).ToList();
        return new PagedResult<AuditLogEntryDto>(items, page, pageSize, total);
    }

    // ---------- incidents ----------

    /// <summary>One incident before the user lookup and the detail text (both done for the final page only).</summary>
    private sealed record Candidate(IncidentDto Dto, long Order, string? RawValues, string? NormalizedEmail);

    private sealed record Source(int Total, IReadOnlyList<Candidate> Items);

    public async Task<PagedResult<IncidentDto>> ListIncidentsAsync(
        IncidentFilter filter, int page, int pageSize, CancellationToken cancellationToken)
    {
        var take = page * pageSize; // the caller keeps this at most SecurityReportRules.MaxIncidentDepth
        var userEmail = await NormalizedEmailOfAsync(filter.UserId, cancellationToken);
        var unknownUser = filter.UserId is not null && userEmail is null; // an unknown user id matches no email-based incident

        bool Wants(string type) => filter.Type is null || string.Equals(filter.Type, type, StringComparison.Ordinal);

        var sources = new List<Source>();
        if (Wants(IncidentTypes.FailedLoginBurstIp) && filter.UserId is null)
        {
            sources.Add(await BurstsAsync(filter, byEmail: false, userEmail: null, cancellationToken));
        }

        if (Wants(IncidentTypes.FailedLoginBurstEmail) && filter.Ip is null && !unknownUser)
        {
            sources.Add(await BurstsAsync(filter, byEmail: true, userEmail, cancellationToken));
        }

        if (Wants(IncidentTypes.Lockout) && !unknownUser)
        {
            sources.Add(await LockoutsAsync(filter, userEmail, take, cancellationToken));
        }

        if (Wants(IncidentTypes.AccessDenied))
        {
            sources.Add(await AuditIncidentsAsync(filter, IncidentTypes.AccessDenied, AuditActions.AccessDenied, take, cancellationToken));
        }

        if (Wants(IncidentTypes.UploadRejected))
        {
            sources.Add(await AuditIncidentsAsync(filter, IncidentTypes.UploadRejected, AuditActions.UploadRejected, take, cancellationToken));
        }

        if (Wants(IncidentTypes.UnusualSessionIps) && filter.Ip is null)
        {
            sources.Add(await UnusualSessionIpsAsync(filter, cancellationToken));
        }

        // Every source is already newest first, so the newest `take` of the union are inside the newest `take` of each source.
        var slice = sources.SelectMany(s => s.Items)
            .OrderByDescending(c => c.Dto.OccurredAt).ThenBy(c => c.Dto.Type, StringComparer.Ordinal).ThenByDescending(c => c.Order)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToList();

        var items = await FinishAsync(slice, cancellationToken);
        return new PagedResult<IncidentDto>(items, page, pageSize, sources.Sum(s => s.Total));
    }

    private async Task<string?> NormalizedEmailOfAsync(Guid? userId, CancellationToken cancellationToken)
    {
        if (userId is not { } id)
        {
            return null;
        }

        return await db.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.Id == id).Select(u => u.NormalizedEmail).FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<Source> LockoutsAsync(IncidentFilter filter, string? userEmail, int take, CancellationToken cancellationToken)
    {
        var from = filter.Window.From;
        var to = filter.Window.To;
        var query = db.LoginAttempts.AsNoTracking()
            .Where(a => !a.Succeeded && a.FailureReason == LockedOutReason && a.AttemptedAt >= from && a.AttemptedAt < to);
        if (filter.Ip is { } ip)
        {
            query = query.Where(a => a.IpAddress == ip);
        }

        if (userEmail is not null)
        {
            query = query.Where(a => a.NormalizedEmail == userEmail);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(a => a.AttemptedAt).ThenByDescending(a => a.Id)
            .Take(take)
            .Select(a => new { a.Id, a.AttemptedAt, a.NormalizedEmail, a.IpAddress })
            .ToListAsync(cancellationToken);

        return new Source(total, rows.Select(r => new Candidate(
            new IncidentDto(r.AttemptedAt, IncidentTypes.Lockout, null, r.NormalizedEmail, r.IpAddress?.ToString(), null, null, null),
            r.Id, null, r.NormalizedEmail)).ToList());
    }

    private async Task<Source> AuditIncidentsAsync(
        IncidentFilter filter, string type, string action, int take, CancellationToken cancellationToken)
    {
        var from = filter.Window.From;
        var to = filter.Window.To;
        var query = db.AuditLogs.AsNoTracking().Where(a => a.Action == action && a.OccurredAt >= from && a.OccurredAt < to);
        if (filter.UserId is { } userId)
        {
            query = query.Where(a => a.UserId == userId);
        }

        if (filter.Ip is { } ip)
        {
            query = query.Where(a => a.IpAddress == ip);
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id)
            .Take(take)
            .Select(a => new { a.Id, a.OccurredAt, a.UserId, a.IpAddress, a.CorrelationId, a.NewValues })
            .ToListAsync(cancellationToken);

        return new Source(total, rows.Select(r => new Candidate(
            new IncidentDto(r.OccurredAt, type, r.UserId, null, r.IpAddress?.ToString(), r.CorrelationId, null, null),
            r.Id, r.NewValues, null)).ToList());
    }

    private async Task<Source> UnusualSessionIpsAsync(IncidentFilter filter, CancellationToken cancellationToken)
    {
        var from = filter.Window.From;
        var to = filter.Window.To;
        var query = db.UserSessions.AsNoTracking().Where(s => s.IpAddress != null && s.CreatedAt >= from && s.CreatedAt < to);
        if (filter.UserId is { } userId)
        {
            query = query.Where(s => s.UserId == userId);
        }

        var minimum = SecurityReportRules.UnusualSessionIpCount;
        var rows = await query
            .GroupBy(s => s.UserId)
            .Select(g => new { UserId = g.Key, Ips = g.Select(s => s.IpAddress).Distinct().Count(), Last = g.Max(s => s.CreatedAt) })
            .Where(g => g.Ips >= minimum)
            .OrderByDescending(g => g.Last).ThenBy(g => g.UserId)
            .Take(SecurityReportRules.MaxAggregateIncidents)
            .ToListAsync(cancellationToken);

        return new Source(rows.Count, rows.Select((r, index) => new Candidate(
            new IncidentDto(r.Last, IncidentTypes.UnusualSessionIps, r.UserId, null, null, null, r.Ips,
                $"{r.Ips} different IP addresses used for sessions in the window"),
            rows.Count - index, null, null)).ToList());
    }

    /// <summary>
    /// "More than 10 failed logins within 15 minutes" per IP address (or per email). A window function counts, for every failed
    /// attempt, the failures of the same IP / email in the 15 minutes up to and including it; the peak of each key is the incident.
    /// A first, cheap pass keeps only the keys with more than 10 failures in the whole window. All values are SQL parameters.
    /// </summary>
    private async Task<Source> BurstsAsync(IncidentFilter filter, bool byEmail, string? userEmail, CancellationToken cancellationToken)
    {
        var from = filter.Window.From;
        var to = filter.Window.To;
        var threshold = SecurityReportRules.BurstThreshold;
        var seconds = (int)SecurityReportRules.BurstWindow.TotalSeconds;
        var cap = SecurityReportRules.MaxAggregateIncidents;
        var ip = filter.Ip?.ToString();

        var rows = byEmail
            ? await db.Database.SqlQuery<BurstRow>($"""
                WITH noisy AS (
                    SELECT normalized_email AS k FROM login_attempts
                    WHERE succeeded = false AND attempted_at >= {from} AND attempted_at < {to}
                      AND (CAST({userEmail} AS text) IS NULL OR normalized_email = {userEmail})
                    GROUP BY normalized_email HAVING count(*) > {threshold}),
                windowed AS (
                    SELECT a.normalized_email AS k, a.attempted_at AS ts,
                           count(*) OVER (PARTITION BY a.normalized_email ORDER BY a.attempted_at
                                          RANGE BETWEEN make_interval(secs => {seconds}) PRECEDING AND CURRENT ROW) AS cnt
                    FROM login_attempts a JOIN noisy n ON n.k = a.normalized_email
                    WHERE a.succeeded = false AND a.attempted_at >= {from} AND a.attempted_at < {to}),
                ranked AS (
                    SELECT k, ts, cnt, row_number() OVER (PARTITION BY k ORDER BY cnt DESC, ts DESC) AS rn
                    FROM windowed WHERE cnt > {threshold})
                SELECT k AS "Key", ts AS "At", CAST(cnt AS integer) AS "Count" FROM ranked WHERE rn = 1
                ORDER BY ts DESC, k LIMIT {cap}
                """).ToListAsync(cancellationToken)
            : await db.Database.SqlQuery<BurstRow>($"""
                WITH noisy AS (
                    SELECT ip_address AS k FROM login_attempts
                    WHERE succeeded = false AND ip_address IS NOT NULL AND attempted_at >= {from} AND attempted_at < {to}
                      AND (CAST({ip} AS text) IS NULL OR host(ip_address) = {ip})
                    GROUP BY ip_address HAVING count(*) > {threshold}),
                windowed AS (
                    SELECT a.ip_address AS k, a.attempted_at AS ts,
                           count(*) OVER (PARTITION BY a.ip_address ORDER BY a.attempted_at
                                          RANGE BETWEEN make_interval(secs => {seconds}) PRECEDING AND CURRENT ROW) AS cnt
                    FROM login_attempts a JOIN noisy n ON n.k = a.ip_address
                    WHERE a.succeeded = false AND a.attempted_at >= {from} AND a.attempted_at < {to}),
                ranked AS (
                    SELECT k, ts, cnt, row_number() OVER (PARTITION BY k ORDER BY cnt DESC, ts DESC) AS rn
                    FROM windowed WHERE cnt > {threshold})
                SELECT host(k) AS "Key", ts AS "At", CAST(cnt AS integer) AS "Count" FROM ranked WHERE rn = 1
                ORDER BY ts DESC, host(k) LIMIT {cap}
                """).ToListAsync(cancellationToken);

        var ordered = rows.OrderByDescending(r => r.At).ThenBy(r => r.Key, StringComparer.Ordinal).ToList();
        var minutes = (int)SecurityReportRules.BurstWindow.TotalMinutes;
        var type = byEmail ? IncidentTypes.FailedLoginBurstEmail : IncidentTypes.FailedLoginBurstIp;
        return new Source(ordered.Count, ordered.Select((r, index) => new Candidate(
            new IncidentDto(
                r.At, type, null, byEmail ? r.Key : null, byEmail ? null : r.Key, null, r.Count,
                $"{r.Count} failed logins within {minutes} minutes"),
            ordered.Count - index, null, byEmail ? r.Key : null)).ToList());
    }

    // Looks the users up for the final page only, and turns the raw audit values into a short, safe detail text.
    private async Task<List<IncidentDto>> FinishAsync(List<Candidate> slice, CancellationToken cancellationToken)
    {
        var ids = slice.Where(c => c.Dto.UserId is not null).Select(c => c.Dto.UserId!.Value).Distinct().ToList();
        var emails = slice.Where(c => c.NormalizedEmail is not null).Select(c => c.NormalizedEmail!).Distinct(StringComparer.Ordinal).ToList();
        var users = ids.Count == 0 && emails.Count == 0
            ? []
            : await db.Users.IgnoreQueryFilters().AsNoTracking()
                .Where(u => ids.Contains(u.Id) || emails.Contains(u.NormalizedEmail!))
                .Select(u => new { u.Id, u.Email, u.NormalizedEmail })
                .ToListAsync(cancellationToken);
        var byId = users.ToDictionary(u => u.Id);
        var byEmail = users.Where(u => u.NormalizedEmail is not null).ToDictionary(u => u.NormalizedEmail!, StringComparer.Ordinal);

        var result = new List<IncidentDto>(slice.Count);
        foreach (var candidate in slice)
        {
            var dto = candidate.Dto;
            if (dto.UserId is { } id && byId.TryGetValue(id, out var byUserId))
            {
                dto = dto with { Email = byUserId.Email };
            }
            else if (candidate.NormalizedEmail is { } normalized && byEmail.TryGetValue(normalized, out var byMail))
            {
                dto = dto with { UserId = byMail.Id, Email = byMail.Email };
            }

            result.Add(dto with { Detail = dto.Detail ?? DetailOf(dto.Type, candidate.RawValues) });
        }

        return result;
    }

    // access.denied: "<status> <method> <route template>". upload.rejected: "<purpose>: <reason>". Only keys the server itself wrote.
    private static string? DetailOf(string type, string? rawValues)
    {
        if (rawValues is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(rawValues);
            var root = document.RootElement;
            string? Text(string name) => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value)
                ? value.ValueKind switch { JsonValueKind.String => value.GetString(), JsonValueKind.Number => value.GetRawText(), _ => null }
                : null;

            var detail = type switch
            {
                IncidentTypes.AccessDenied => string.Join(' ', new[] { Text("status"), Text("method"), Text("route") }.Where(p => p is not null)),
                IncidentTypes.UploadRejected => string.Join(": ", new[] { Text("purpose"), Text("reason") }.Where(p => p is not null)),
                _ => null,
            };
            return string.IsNullOrEmpty(detail) ? null : detail.Length > DetailMaxLength ? detail[..DetailMaxLength] : detail;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The columns of the burst queries; the property names are the column aliases.</summary>
#pragma warning disable CA1812 // Created by EF Core when it reads the SqlQuery result.
    private sealed class BurstRow
#pragma warning restore CA1812
    {
        public string Key { get; set; } = string.Empty;

        public DateTimeOffset At { get; set; }

        public int Count { get; set; }
    }
}
