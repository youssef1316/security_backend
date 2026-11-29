using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Courses;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Courses;

/// <summary>
/// Courses, offerings and the course-scope CourseDirector row behind <see cref="ICourseDirectorGateway"/>. Reads are
/// <c>AsNoTracking</c> projections; writes change tracked entities and the service saves once with the audit rows.
/// </summary>
internal sealed class CourseDirectorGateway(AppDbContext db, IClock clock) : ICourseDirectorGateway
{
    public async Task<bool> IsActiveCourseDirectorAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        return await (
                from userRole in db.UserRoles.AsNoTracking()
                join role in db.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                join user in db.Users.AsNoTracking() on userRole.UserId equals user.Id // soft-deleted users drop out here
                where userRole.UserId == userId
                      && role.Name == RoleNames.CourseDirector
                      && userRole.ScopeType == ScopeType.Global
                      && userRole.ValidFrom <= now
                      && (userRole.ValidUntil == null || userRole.ValidUntil > now)
                      && user.IsActive
                select userRole.UserId)
            .AnyAsync(cancellationToken);
    }

    public Task<Guid?> FindUserDepartmentAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.DepartmentId).FirstOrDefaultAsync(cancellationToken);

    public Task<bool> DepartmentExistsAsync(Guid departmentId, CancellationToken cancellationToken) =>
        db.Departments.AsNoTracking().AnyAsync(d => d.Id == departmentId, cancellationToken);

    public Task<Guid?> FindProgrammeDepartmentAsync(Guid programmeId, CancellationToken cancellationToken) =>
        db.Programmes.AsNoTracking().Where(p => p.Id == programmeId).Select(p => (Guid?)p.DepartmentId).FirstOrDefaultAsync(cancellationToken);

    public Task<bool> CourseCodeExistsAsync(string code, CancellationToken cancellationToken) =>
        // The unique index also covers soft-deleted courses (D14), so look at deleted rows too.
        db.Courses.IgnoreQueryFilters().AsNoTracking().AnyAsync(c => c.Code == code, cancellationToken);

    public void AddCourse(Course course) => db.Courses.Add(course);

    public Task<CourseRef?> FindCourseAsync(Guid courseId, CancellationToken cancellationToken) =>
        db.Courses.AsNoTracking()
            .Where(c => c.Id == courseId)
            .Select(c => new CourseRef(c.Id, c.DepartmentId, c.Code, c.Title))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> OfferingExistsAsync(Guid courseId, string academicYear, string term, CancellationToken cancellationToken) =>
        db.CourseOfferings.AsNoTracking()
            .AnyAsync(o => o.CourseId == courseId && o.AcademicYear == academicYear && o.Term == term, cancellationToken);

    public void AddOffering(CourseOffering offering) => db.CourseOfferings.Add(offering);

    public Task<CourseOffering?> FindOfferingForUpdateAsync(Guid offeringId, CancellationToken cancellationToken) =>
        // The course join applies the soft-delete filter: an offering of a deleted course does not exist here (like in the access check).
        (from offering in db.CourseOfferings
         join course in db.Courses on offering.CourseId equals course.Id
         where offering.Id == offeringId
         select offering).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> AddOfferingDirectorRoleAsync(Guid userId, Guid offeringId, Guid assignedBy, CancellationToken cancellationToken)
    {
        var roleId = await db.Roles.Where(r => r.Name == RoleNames.CourseDirector)
            .Select(r => (Guid?)r.Id).FirstOrDefaultAsync(cancellationToken);
        if (roleId is null)
        {
            return false;
        }

        // A brand-new offering has no rows yet, so this is always an insert (the key is user, role, scope).
        db.UserRoles.Add(UserRole.ForOffering(userId, roleId.Value, offeringId, assignedBy, clock.UtcNow, validUntil: null));
        return true;
    }

    public async Task<PagedResult<OfferingDto>> ListDirectedOfferingsAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;

        // The same two conditions as the S5 link: course_director_id is the user AND a valid course-scope row exists.
        // The join on courses applies the soft-delete filter: offerings of a deleted course are not listed.
        var query =
            from offering in db.CourseOfferings.AsNoTracking()
            join course in db.Courses.AsNoTracking() on offering.CourseId equals course.Id
            where offering.CourseDirectorId == userId
                  && db.UserRoles.Any(ur => ur.UserId == userId
                                            && ur.ScopeType == ScopeType.Course
                                            && ur.ScopeId == offering.Id
                                            && ur.ValidFrom <= now
                                            && (ur.ValidUntil == null || ur.ValidUntil > now)
                                            && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == RoleNames.CourseDirector))
            select new { offering, course };

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(x => x.offering.AcademicYear).ThenBy(x => x.course.Code).ThenBy(x => x.offering.Term).ThenBy(x => x.offering.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new
            {
                x.offering.Id,
                CourseId = x.course.Id,
                x.course.Code,
                x.course.Title,
                x.offering.AcademicYear,
                x.offering.Term,
                x.offering.StartDate,
                x.offering.EndDate,
                x.offering.PassingGrade,
                x.offering.WeekCount,
            })
            .ToListAsync(cancellationToken);

        // The weeks are calculated from the start date, not stored, so they are built after the query.
        var dtos = items.Select(r => new OfferingDto(
            r.Id, r.CourseId, r.Code, r.Title, r.AcademicYear, r.Term, r.StartDate, r.EndDate, r.PassingGrade, r.WeekCount,
            OfferingWeekDto.For(r.StartDate, r.WeekCount))).ToList();
        return new PagedResult<OfferingDto>(dtos, page, pageSize, total);
    }
}
