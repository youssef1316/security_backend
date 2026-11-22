using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Security;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Reports;

/// <summary>
/// The access report (S11, guide section 13.6): who has which role on which offering, and what each user did inside the window.
/// Read-only <c>AsNoTracking</c> projections. It selects ONLY ids, names, times, IPs and counts: the audit value columns
/// (<c>old_values</c> / <c>new_values</c>) are never read, so a grade mark or feedback cannot reach the report, and no course
/// content or submission data is touched. Users are ordered by email; deleted accounts are not listed.
/// </summary>
internal sealed class AccessReportGateway(AppDbContext db) : IAccessReportGateway
{
    private sealed record UserRow(Guid Id, string Email, string FullName, bool IsActive, string NormalizedEmail);

    private sealed record RoleRow(
        Guid UserId, string Role, ScopeType ScopeType, Guid ScopeId, string? CourseCode, string? AcademicYear, string? Term,
        DateTimeOffset ValidFrom, DateTimeOffset? ValidUntil, Guid? AssignedBy, string? AssignedByEmail);

    private sealed record Activity(
        Dictionary<Guid, int> Sessions,
        Dictionary<Guid, (int Succeeded, int Failed, DateTimeOffset? Last)> Logins,
        Dictionary<Guid, (int Privileged, int Denied)> Actions);

    public async Task<Result<AccessReportDto>> GetReportAsync(
        ReportWindow window, Guid? userId, int page, int pageSize, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var users = UsersQuery(userId);
        var total = await users.CountAsync(cancellationToken);
        if (userId is not null && total == 0)
        {
            return Result<AccessReportDto>.Fail(UserNotFound());
        }

        var rows = await users
            .OrderBy(u => u.NormalizedEmail).ThenBy(u => u.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(u => new UserRow(u.Id, u.Email ?? string.Empty, u.FullName, u.IsActive, u.NormalizedEmail ?? string.Empty))
            .ToListAsync(cancellationToken);
        var ids = rows.Select(r => r.Id).ToArray();

        var roles = (await RolesAsync(window, ids, SecurityReportRules.MaxCsvRows, cancellationToken)).ToLookup(r => r.UserId);
        var activity = await ActivityAsync(window, ids, cancellationToken);
        var sessions = (await SessionItemsAsync(window, ids, cancellationToken)).ToLookup(s => s.UserId);
        var attempts = (await LoginItemsAsync(window, ids, cancellationToken)).ToLookup(s => s.UserId);
        var actions = (await ActionItemsAsync(window, ids, cancellationToken)).ToLookup(s => s.UserId);

        var items = rows.Select(user =>
        {
            var logins = activity.Logins.GetValueOrDefault(user.Id);
            var counted = activity.Actions.GetValueOrDefault(user.Id);
            return new AccessReportUserDto(
                user.Id, user.Email, user.FullName, user.IsActive,
                roles[user.Id].Select(r => ToRoleDto(r, now)).ToList(),
                new AccessSectionDto<AccessSessionDto>(
                    activity.Sessions.GetValueOrDefault(user.Id),
                    sessions[user.Id].OrderByDescending(s => s.CreatedAt)
                        .Select(s => new AccessSessionDto(s.CreatedAt, s.LastSeenAt, s.IpAddress?.ToString(), s.RevokedAt)).ToList()),
                new AccessLoginsDto(
                    logins.Succeeded, logins.Failed,
                    attempts[user.Id].OrderByDescending(a => a.AttemptedAt)
                        .Select(a => new AccessLoginAttemptDto(a.AttemptedAt, a.IpAddress?.ToString(), a.Succeeded, a.FailureReason)).ToList()),
                new AccessSectionDto<AccessActionDto>(
                    counted.Privileged,
                    actions[user.Id].OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id)
                        .Select(a => new AccessActionDto(a.OccurredAt, a.Action, a.EntityType, a.EntityId, a.IpAddress?.ToString(), a.CorrelationId)).ToList()),
                counted.Denied);
        }).ToList();

        return Result<AccessReportDto>.Ok(new AccessReportDto(
            window.From, window.To, now, SecurityReportRules.MaxAccessItemsPerSection, page, pageSize, total, items));
    }

    public async Task<Result<IReadOnlyList<AccessCsvRow>>> ListCsvRowsAsync(
        ReportWindow window, Guid? userId, int maxRows, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var users = UsersQuery(userId);
        var userCount = await users.CountAsync(cancellationToken);
        if (userId is not null && userCount == 0)
        {
            return Result<IReadOnlyList<AccessCsvRow>>.Fail(UserNotFound());
        }

        if (userCount > maxRows)
        {
            return Result<IReadOnlyList<AccessCsvRow>>.Fail(TooLarge(maxRows));
        }

        var rows = await users
            .OrderBy(u => u.NormalizedEmail).ThenBy(u => u.Id)
            .Select(u => new UserRow(u.Id, u.Email ?? string.Empty, u.FullName, u.IsActive, u.NormalizedEmail ?? string.Empty))
            .ToListAsync(cancellationToken);
        var ids = rows.Select(r => r.Id).ToArray();

        // One more than the cap is enough to know the export is too big.
        var roleRows = await RolesAsync(window, ids, maxRows + 1, cancellationToken);
        if (roleRows.Count > maxRows)
        {
            return Result<IReadOnlyList<AccessCsvRow>>.Fail(TooLarge(maxRows));
        }

        var roles = roleRows.ToLookup(r => r.UserId);
        var activity = await ActivityAsync(window, ids, cancellationToken);

        var result = new List<AccessCsvRow>();
        foreach (var user in rows)
        {
            var logins = activity.Logins.GetValueOrDefault(user.Id);
            var counted = activity.Actions.GetValueOrDefault(user.Id);
            var sessions = activity.Sessions.GetValueOrDefault(user.Id);

            AccessCsvRow Line(RoleRow? role) => new(
                user.Id, user.Email, user.FullName, user.IsActive,
                role?.Role, role is null ? null : ScopeName(role.ScopeType), role?.CourseCode, role?.AcademicYear, role?.Term,
                role is { ScopeType: ScopeType.Course } ? role.ScopeId : null,
                role?.ValidFrom, role?.ValidUntil, role is null ? null : IsCurrent(role, now), role?.AssignedByEmail,
                sessions, logins.Succeeded, logins.Failed, logins.Last, counted.Privileged, counted.Denied);

            var own = roles[user.Id].ToList();
            if (own.Count == 0)
            {
                result.Add(Line(null));
            }
            else
            {
                result.AddRange(own.Select(Line));
            }

            if (result.Count > maxRows)
            {
                return Result<IReadOnlyList<AccessCsvRow>>.Fail(TooLarge(maxRows));
            }
        }

        return Result<IReadOnlyList<AccessCsvRow>>.Ok(result);
    }

    private IQueryable<SecureLearn.Domain.Entities.User> UsersQuery(Guid? userId)
    {
        var users = db.Users.AsNoTracking(); // the soft-delete filter hides deleted accounts
        return userId is { } id ? users.Where(u => u.Id == id) : users;
    }

    // Role assignments that overlap the window (a role that ended before it, or starts after it, is not part of the period).
    private async Task<List<RoleRow>> RolesAsync(ReportWindow window, Guid[] ids, int limit, CancellationToken cancellationToken)
    {
        var start = window.From;
        var end = window.To;
        var query =
            from ur in db.UserRoles.AsNoTracking()
            join r in db.Roles.AsNoTracking() on ur.RoleId equals r.Id
            join o in db.CourseOfferings.AsNoTracking() on ur.ScopeId equals o.Id into offerings
            from o in offerings.DefaultIfEmpty()
            join c in db.Courses.IgnoreQueryFilters().AsNoTracking() on o.CourseId equals c.Id into courses
            from c in courses.DefaultIfEmpty()
            join ab in db.Users.IgnoreQueryFilters().AsNoTracking() on ur.AssignedBy equals (Guid?)ab.Id into assigners
            from ab in assigners.DefaultIfEmpty()
            where ids.Contains(ur.UserId) && ur.ValidFrom < end && (ur.ValidUntil == null || ur.ValidUntil > start)
            orderby ur.UserId, r.Name, ur.ScopeType, c.Code, ur.ValidFrom, ur.ScopeId
            select new RoleRow(ur.UserId, r.Name!, ur.ScopeType, ur.ScopeId, c.Code, o.AcademicYear, o.Term, ur.ValidFrom, ur.ValidUntil, ur.AssignedBy, ab.Email);

        return await query.Take(limit).ToListAsync(cancellationToken);
    }

    // The exact counts of the window, for the given users: sessions, login attempts (matched by email), privileged actions, refusals.
    private async Task<Activity> ActivityAsync(ReportWindow window, Guid[] ids, CancellationToken cancellationToken)
    {
        var start = window.From;
        var end = window.To;
        var notPrivileged = SecurityReportRules.NotPrivilegedActions.ToArray();

        var sessions = await db.UserSessions.AsNoTracking()
            .Where(s => ids.Contains(s.UserId) && s.CreatedAt >= start && s.CreatedAt < end)
            .GroupBy(s => s.UserId)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.UserId, g => g.Count, cancellationToken);

        var loginRows = await (
                from a in db.LoginAttempts.AsNoTracking()
                join u in db.Users.AsNoTracking() on a.NormalizedEmail equals u.NormalizedEmail
                where ids.Contains(u.Id) && a.AttemptedAt >= start && a.AttemptedAt < end
                group a by u.Id into g
                select new
                {
                    UserId = g.Key,
                    Succeeded = g.Count(a => a.Succeeded),
                    Failed = g.Count(a => !a.Succeeded),
                    Last = g.Where(a => a.Succeeded).Max(a => (DateTimeOffset?)a.AttemptedAt),
                })
            .ToListAsync(cancellationToken);

        var actionRows = await db.AuditLogs.AsNoTracking()
            .Where(a => a.UserId != null && ids.Contains(a.UserId.Value) && a.OccurredAt >= start && a.OccurredAt < end)
            .GroupBy(a => a.UserId!.Value)
            .Select(g => new
            {
                UserId = g.Key,
                Privileged = g.Count(a => !notPrivileged.Contains(a.Action)),
                Denied = g.Count(a => a.Action == AuditActions.AccessDenied),
            })
            .ToListAsync(cancellationToken);

        return new Activity(
            sessions,
            loginRows.ToDictionary(r => r.UserId, r => (r.Succeeded, r.Failed, r.Last)),
            actionRows.ToDictionary(r => r.UserId, r => (r.Privileged, r.Denied)));
    }

    // The newest few items per user (a correlated query with LIMIT, one SQL statement for all users of the page).
    private async Task<List<SessionItem>> SessionItemsAsync(ReportWindow window, Guid[] ids, CancellationToken cancellationToken)
    {
        var start = window.From;
        var end = window.To;
        var n = SecurityReportRules.MaxAccessItemsPerSection;
        return await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .SelectMany(
                u => db.UserSessions.Where(s => s.UserId == u.Id && s.CreatedAt >= start && s.CreatedAt < end)
                    .OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id).Take(n),
                (u, s) => new SessionItem(s.UserId, s.CreatedAt, s.LastSeenAt, s.IpAddress, s.RevokedAt))
            .ToListAsync(cancellationToken);
    }

    private async Task<List<LoginItem>> LoginItemsAsync(ReportWindow window, Guid[] ids, CancellationToken cancellationToken)
    {
        var start = window.From;
        var end = window.To;
        var n = SecurityReportRules.MaxAccessItemsPerSection;
        return await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .SelectMany(
                u => db.LoginAttempts.Where(a => a.NormalizedEmail == u.NormalizedEmail && a.AttemptedAt >= start && a.AttemptedAt < end)
                    .OrderByDescending(a => a.AttemptedAt).ThenByDescending(a => a.Id).Take(n),
                (u, a) => new LoginItem(u.Id, a.AttemptedAt, a.IpAddress, a.Succeeded, a.FailureReason))
            .ToListAsync(cancellationToken);
    }

    // Only action, entity and context columns: never old_values / new_values.
    private async Task<List<ActionItem>> ActionItemsAsync(ReportWindow window, Guid[] ids, CancellationToken cancellationToken)
    {
        var start = window.From;
        var end = window.To;
        var n = SecurityReportRules.MaxAccessItemsPerSection;
        var notPrivileged = SecurityReportRules.NotPrivilegedActions.ToArray();
        return await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .SelectMany(
                u => db.AuditLogs.Where(a => a.UserId == u.Id && a.OccurredAt >= start && a.OccurredAt < end && !notPrivileged.Contains(a.Action))
                    .OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id).Take(n),
                (u, a) => new ActionItem(u.Id, a.Id, a.OccurredAt, a.Action, a.EntityType, a.EntityId, a.IpAddress, a.CorrelationId))
            .ToListAsync(cancellationToken);
    }

    private sealed record SessionItem(Guid UserId, DateTimeOffset CreatedAt, DateTimeOffset LastSeenAt, System.Net.IPAddress? IpAddress, DateTimeOffset? RevokedAt);

    private sealed record LoginItem(Guid UserId, DateTimeOffset AttemptedAt, System.Net.IPAddress? IpAddress, bool Succeeded, string? FailureReason);

    private sealed record ActionItem(
        Guid UserId, long Id, DateTimeOffset OccurredAt, string Action, string? EntityType, string? EntityId,
        System.Net.IPAddress? IpAddress, string? CorrelationId);

    private static AccessRoleDto ToRoleDto(RoleRow r, DateTimeOffset now) => new(
        r.Role, ScopeName(r.ScopeType), r.ScopeType == ScopeType.Course ? r.ScopeId : null, r.CourseCode, r.AcademicYear, r.Term,
        r.ValidFrom, r.ValidUntil, IsCurrent(r, now), r.AssignedBy, r.AssignedByEmail);

    private static string ScopeName(ScopeType scope) => scope == ScopeType.Global ? "global" : "course";

    private static bool IsCurrent(RoleRow r, DateTimeOffset now) => r.ValidFrom <= now && (r.ValidUntil is null || r.ValidUntil > now);

    private static Error UserNotFound() => Errors.NotFound("user.not_found", "The user was not found.");

    private static Error TooLarge(int maxRows) =>
        Errors.Validation(
            "report.too_large", $"The report would have more than {maxRows} rows. Narrow the time window or choose one user.",
            new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                ["from"] = [$"The report would have more than {maxRows} rows. Narrow the time window or choose one user (userId)."],
            });
}
