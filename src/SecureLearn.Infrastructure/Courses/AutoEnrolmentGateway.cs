using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Courses;

/// <summary>Bulk "who may be enrolled automatically" reads behind <see cref="IAutoEnrolmentGateway"/> (D109). Projections only, nothing is written.</summary>
internal sealed class AutoEnrolmentGateway(AppDbContext db, IClock clock) : IAutoEnrolmentGateway
{
    public async Task<IReadOnlyList<Guid>> ListEligibleStudentIdsAsync(
        Guid departmentId, Guid offeringId, Guid excludedUserId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var staff = EnrolmentQueries.StaffRows(db, now);
        return await EnrolmentQueries.EnrollableStudents(db, now)
            .Where(u => u.DepartmentId == departmentId
                        && u.Id != excludedUserId
                        // Any status counts: a student the Students Admin withdrew is NOT added back.
                        && !db.Enrolments.Any(e => e.StudentId == u.Id && e.OfferingId == offeringId)
                        && !staff.Any(ur => ur.UserId == u.Id && ur.ScopeId == offeringId))
            .OrderBy(u => u.Id)
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> ListOfferingsWithoutMembershipAsync(
        Guid studentId, IReadOnlyCollection<Guid> offeringIds, CancellationToken cancellationToken)
    {
        if (offeringIds.Count == 0)
        {
            return [];
        }

        var enrolled = await db.Enrolments.AsNoTracking()
            .Where(e => e.StudentId == studentId && offeringIds.Contains(e.OfferingId))
            .Select(e => e.OfferingId)
            .ToListAsync(cancellationToken);
        var staffOn = await EnrolmentQueries.StaffRows(db, clock.UtcNow)
            .Where(ur => ur.UserId == studentId && offeringIds.Contains(ur.ScopeId))
            .Select(ur => ur.ScopeId)
            .ToListAsync(cancellationToken);

        return [.. offeringIds.Except(enrolled).Except(staffOn).Order()];
    }
}
