using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Courses;

/// <summary>
/// Offerings and course-scope CourseDirector rows behind <see cref="IOfferingHandoverGateway"/> (D103). The read is an
/// <c>AsNoTracking</c> projection; the write changes tracked entities and the service saves once with the audit rows.
/// </summary>
internal sealed class OfferingHandoverGateway(AppDbContext db, IClock clock) : IOfferingHandoverGateway
{
    public Task<bool> DepartmentExistsAsync(Guid departmentId, CancellationToken cancellationToken) =>
        db.Departments.AsNoTracking().AnyAsync(d => d.Id == departmentId, cancellationToken); // the soft-delete filter hides deleted departments

    public async Task<IReadOnlyList<HandoverOffering>> ListActiveOfferingsAsync(Guid departmentId, DateOnly today, CancellationToken cancellationToken) =>
        await (
                // The join on courses applies the course soft-delete filter: offerings of a deleted course are never handed over.
                from offering in db.CourseOfferings.AsNoTracking()
                join course in db.Courses.AsNoTracking() on offering.CourseId equals course.Id
                where course.DepartmentId == departmentId && offering.EndDate >= today
                orderby offering.Id
                select new HandoverOffering(offering.Id, offering.CourseDirectorId))
            .ToListAsync(cancellationToken);

    public async Task LockOfferingsAsync(IReadOnlyCollection<Guid> offeringIds, CancellationToken cancellationToken)
    {
        // Always the same order (by id), so two handovers that share offerings wait for each other instead of deadlocking.
        foreach (var offeringId in offeringIds.Order())
        {
            await OfferingMembershipLock.AcquireAsync(db, offeringId, cancellationToken);
        }
    }

    public Task<bool> HasLiveEnrolmentOnAnyAsync(Guid userId, IReadOnlyCollection<Guid> offeringIds, CancellationToken cancellationToken) =>
        db.Enrolments.AsNoTracking().AnyAsync(
            e => e.StudentId == userId && offeringIds.Contains(e.OfferingId) && e.Status != EnrolmentStatus.Withdrawn, cancellationToken);

    public async Task<bool> HandOverAsync(Guid offeringId, Guid newDirectorId, Guid assignedBy, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var roleId = await db.Roles.Where(r => r.Name == RoleNames.CourseDirector)
            .Select(r => (Guid?)r.Id).FirstOrDefaultAsync(cancellationToken);
        if (roleId is null)
        {
            return false;
        }

        var offering = await db.CourseOfferings.FirstAsync(o => o.Id == offeringId, cancellationToken);
        var previousDirectorId = offering.CourseDirectorId;

        if (previousDirectorId != newDirectorId)
        {
            // The old director's link ends now (valid_until = now, the row stays for history, D54).
            var previousRow = await db.UserRoles.FirstOrDefaultAsync(
                ur => ur.UserId == previousDirectorId && ur.RoleId == roleId && ur.ScopeType == ScopeType.Course && ur.ScopeId == offeringId,
                cancellationToken);
            if (previousRow is not null && previousRow.IsValidAt(now))
            {
                previousRow.Revoke(now);
            }

            offering.ChangeDirector(newDirectorId);
        }

        // The key is (user, role, scope): an ended row keeps its place, so it is reinstated, not duplicated.
        var existing = await db.UserRoles.FirstOrDefaultAsync(
            ur => ur.UserId == newDirectorId && ur.RoleId == roleId && ur.ScopeId == offeringId, cancellationToken);
        if (existing is null)
        {
            db.UserRoles.Add(UserRole.ForOffering(newDirectorId, roleId.Value, offeringId, assignedBy, now, validUntil: null));
        }
        else if (!existing.IsValidAt(now))
        {
            existing.Reinstate(assignedBy, now);
        }

        return true;
    }
}
