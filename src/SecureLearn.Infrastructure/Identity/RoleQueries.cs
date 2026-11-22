using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Identity;

internal static class RoleQueries
{
    /// <summary>
    /// The roles a user holds RIGHT NOW: rows whose validity window contains <paramref name="now"/>. Identity's own
    /// role lookup ignores the window, so an expired TA assignment would still show up; this does not.
    /// </summary>
    public static async Task<List<RoleAssignmentDto>> GetValidAsync(
        AppDbContext db, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var rows = await (
                from userRole in db.UserRoles.AsNoTracking()
                join role in db.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                where userRole.UserId == userId
                      && userRole.ValidFrom <= now
                      && (userRole.ValidUntil == null || userRole.ValidUntil > now)
                orderby role.Name, userRole.ScopeId
                select new { role.Name, userRole.ScopeType, userRole.ScopeId })
            .ToListAsync(cancellationToken);

        return rows
            .Where(r => r.Name is not null)
            .Select(r => new RoleAssignmentDto(
                r.Name!,
                r.ScopeType == ScopeType.Global ? "global" : "course",
                r.ScopeType == ScopeType.Global ? null : r.ScopeId))
            .ToList();
    }

    /// <summary>The valid roles of several users in one query (for list pages), keyed by user id.</summary>
    public static async Task<Dictionary<Guid, List<RoleAssignmentDto>>> GetValidForUsersAsync(
        AppDbContext db, IReadOnlyCollection<Guid> userIds, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var rows = await (
                from userRole in db.UserRoles.AsNoTracking()
                join role in db.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                where userIds.Contains(userRole.UserId)
                      && userRole.ValidFrom <= now
                      && (userRole.ValidUntil == null || userRole.ValidUntil > now)
                orderby role.Name, userRole.ScopeId
                select new { userRole.UserId, role.Name, userRole.ScopeType, userRole.ScopeId })
            .ToListAsync(cancellationToken);

        return rows
            .Where(r => r.Name is not null)
            .GroupBy(r => r.UserId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(r => new RoleAssignmentDto(
                    r.Name!,
                    r.ScopeType == ScopeType.Global ? "global" : "course",
                    r.ScopeType == ScopeType.Global ? null : r.ScopeId)).ToList());
    }
}
