using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Content;

/// <summary>
/// The offerings a student is linked to for READING their own results (own submissions and published grades). The conditions
/// mirror <c>CourseAccessService</c>: an ACTIVE or COMPLETED enrolment (D43; withdrawn is no link), a valid global Student role,
/// an active user (the soft-delete filter on users applies), and a course that is not soft-deleted.
/// </summary>
internal static class StudentLinks
{
    public static IQueryable<Guid> LinkedOfferingIds(AppDbContext db, Guid studentId, DateTimeOffset now) =>
        from enrolment in db.Enrolments.AsNoTracking()
        where enrolment.StudentId == studentId
              && (enrolment.Status == EnrolmentStatus.Active || enrolment.Status == EnrolmentStatus.Completed)
              && db.Users.Any(u => u.Id == studentId && u.IsActive)
              && db.UserRoles.Any(ur => ur.UserId == studentId
                                        && ur.ScopeType == ScopeType.Global
                                        && ur.ValidFrom <= now
                                        && (ur.ValidUntil == null || ur.ValidUntil > now)
                                        && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == RoleNames.Student))
              && db.CourseOfferings.Any(o => o.Id == enrolment.OfferingId && db.Courses.Any(c => c.Id == o.CourseId))
        select enrolment.OfferingId;
}
