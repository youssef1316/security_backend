using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Staff;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Courses;

/// <summary>
/// Course-scope TA / Lecturer rows (<c>user_roles</c>) and the staff directory behind <see cref="IStaffAssignmentGateway"/>.
/// Reads are <c>AsNoTracking</c> projections that never select email, hash, stamp or any account state beyond what the port names.
/// </summary>
internal sealed class StaffAssignmentGateway(AppDbContext db, IClock clock) : IStaffAssignmentGateway
{
    private static readonly string[] StaffRoleNames = [RoleNames.TA, RoleNames.Lecturer];
    private static readonly string[] SystemRoleNames = [RoleNames.StudentsAdmin, RoleNames.SystemAdmin];

    public Task LockOfferingMembershipAsync(Guid offeringId, CancellationToken cancellationToken) =>
        // Shared with the enrolment gateway (S8), so the D44 checks of both use cases cannot interleave.
        OfferingMembershipLock.AcquireAsync(db, offeringId, cancellationToken);

    public async Task<IReadOnlyList<StaffMemberDto>> ListCurrentAsync(Guid offeringId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var rows = await (
                from userRole in db.UserRoles.AsNoTracking()
                join role in db.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                join user in db.Users.AsNoTracking() on userRole.UserId equals user.Id
                where userRole.ScopeType == ScopeType.Course
                      && userRole.ScopeId == offeringId
                      && StaffRoleNames.Contains(role.Name!)
                      && userRole.ValidFrom <= now
                      && (userRole.ValidUntil == null || userRole.ValidUntil > now)
                orderby user.FullName, role.Name, user.Id
                select new { user.Id, user.FullName, user.UniversityId, role.Name, userRole.ValidFrom, userRole.ValidUntil })
            .ToListAsync(cancellationToken);

        return rows.Select(r => new StaffMemberDto(r.Id, r.FullName, r.UniversityId, r.Name!, r.ValidFrom, r.ValidUntil)).ToList();
    }

    public async Task<StaffTarget?> FindTargetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.FullName, u.UniversityId, u.IsActive })
            .FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return null;
        }

        var now = clock.UtcNow;
        var roles = await (
                from userRole in db.UserRoles.AsNoTracking()
                join role in db.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                where userRole.UserId == userId
                      && userRole.ScopeType == ScopeType.Global
                      && userRole.ValidFrom <= now
                      && (userRole.ValidUntil == null || userRole.ValidUntil > now)
                select role.Name)
            .ToListAsync(cancellationToken);

        return new StaffTarget(
            user.Id, user.FullName, user.UniversityId, user.IsActive,
            roles.Where(r => r is not null).Select(r => r!).ToHashSet(StringComparer.Ordinal));
    }

    public Task<bool> HasLiveEnrolmentAsync(Guid userId, Guid offeringId, CancellationToken cancellationToken) =>
        db.Enrolments.AsNoTracking().AnyAsync(
            e => e.StudentId == userId && e.OfferingId == offeringId && e.Status != EnrolmentStatus.Withdrawn, cancellationToken);

    public async Task<StaffAssignOutcome> AssignAsync(
        Guid userId, string role, Guid offeringId, Guid assignedBy, DateTimeOffset? validUntil, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var roleId = await db.Roles.Where(r => r.Name == role).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(cancellationToken);
        if (roleId is null)
        {
            return StaffAssignOutcome.RoleMissing;
        }

        // The key is (user, role, scope): an ended or expired row keeps its place, so it is reinstated, not duplicated.
        var existing = await db.UserRoles.FirstOrDefaultAsync(
            ur => ur.UserId == userId && ur.RoleId == roleId && ur.ScopeId == offeringId, cancellationToken);
        if (existing is null)
        {
            db.UserRoles.Add(UserRole.ForOffering(userId, roleId.Value, offeringId, assignedBy, now, validUntil));
            return StaffAssignOutcome.Assigned;
        }

        if (existing.IsValidAt(now))
        {
            return StaffAssignOutcome.AlreadyAssigned;
        }

        existing.Reinstate(assignedBy, now, validUntil);
        return StaffAssignOutcome.Assigned;
    }

    public async Task<bool> RevokeAsync(Guid userId, string role, Guid offeringId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var roleId = await db.Roles.Where(r => r.Name == role).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(cancellationToken);
        if (roleId is null)
        {
            return false;
        }

        var row = await db.UserRoles.FirstOrDefaultAsync(
            ur => ur.UserId == userId && ur.RoleId == roleId && ur.ScopeType == ScopeType.Course && ur.ScopeId == offeringId, cancellationToken);
        if (row is null || !row.IsValidAt(now))
        {
            return false;
        }

        row.Revoke(now); // valid_until = now; the row stays for history
        return true;
    }

    public async Task<PagedResult<StaffDirectoryEntryDto>> SearchDirectoryAsync(
        string? role, string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var wanted = role is null ? StaffRoleNames : [role];

        // Active people holding a valid GLOBAL TA/Lecturer marker, and no Students Admin / System Admin role (those roles
        // have no academic access, so they can never be offered as staff). The soft-delete filter hides deleted accounts.
        var query = db.Users.AsNoTracking().Where(u =>
            u.IsActive
            && db.UserRoles.Any(ur => ur.UserId == u.Id
                                      && ur.ScopeType == ScopeType.Global
                                      && ur.ValidFrom <= now
                                      && (ur.ValidUntil == null || ur.ValidUntil > now)
                                      && db.Roles.Any(r => r.Id == ur.RoleId && wanted.Contains(r.Name!)))
            && !db.UserRoles.Any(ur => ur.UserId == u.Id
                                       && ur.ScopeType == ScopeType.Global
                                       && ur.ValidFrom <= now
                                       && (ur.ValidUntil == null || ur.ValidUntil > now)
                                       && db.Roles.Any(r => r.Id == ur.RoleId && SystemRoleNames.Contains(r.Name!))));

        if (!string.IsNullOrEmpty(search))
        {
            // User text only ever travels as a parameter. Name and university id only: email is never searchable here.
            var pattern = $"%{LikePattern.Escape(search)}%";
            query = query.Where(u => EF.Functions.ILike(u.FullName, pattern, "\\")
                                     || (u.UniversityId != null && EF.Functions.ILike(u.UniversityId, pattern, "\\")));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(u => u.FullName).ThenBy(u => u.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(u => new StaffDirectoryEntryDto(u.Id, u.FullName, u.UniversityId))
            .ToListAsync(cancellationToken);
        return new PagedResult<StaffDirectoryEntryDto>(items, page, pageSize, total);
    }
}
