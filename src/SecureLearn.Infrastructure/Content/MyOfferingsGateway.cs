using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Courses;
using SecureLearn.Application.Features.Enrolments;
using SecureLearn.Application.Features.MyOfferings;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Content;

/// <summary>
/// "My offerings" for students and staff. The conditions mirror the course-scope check (<c>CourseAccessService</c>): the
/// role row must be valid right now and the course must not be soft-deleted (the join on courses applies the filter).
/// </summary>
internal sealed class MyOfferingsGateway(AppDbContext db, IClock clock) : IMyOfferingsGateway
{
    public async Task<PagedResult<StudentOfferingDto>> ListStudentOfferingsAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;

        // Like the access service: enrolments only count together with a valid global Student role (and an active user).
        var isStudent = await (
                from userRole in db.UserRoles.AsNoTracking()
                join role in db.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                join user in db.Users.AsNoTracking() on userRole.UserId equals user.Id
                where userRole.UserId == userId
                      && role.Name == RoleNames.Student
                      && userRole.ScopeType == ScopeType.Global
                      && userRole.ValidFrom <= now
                      && (userRole.ValidUntil == null || userRole.ValidUntil > now)
                      && user.IsActive
                select userRole.UserId)
            .AnyAsync(cancellationToken);
        if (!isStudent)
        {
            return new PagedResult<StudentOfferingDto>([], page, pageSize, 0);
        }

        var query =
            from enrolment in db.Enrolments.AsNoTracking()
            join offering in db.CourseOfferings.AsNoTracking() on enrolment.OfferingId equals offering.Id
            join course in db.Courses.AsNoTracking() on offering.CourseId equals course.Id
            where enrolment.StudentId == userId
                  && (enrolment.Status == EnrolmentStatus.Active || enrolment.Status == EnrolmentStatus.Completed)
            select new { enrolment.Status, offering, course };

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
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
                x.Status,
            })
            .ToListAsync(cancellationToken);

        var items = rows.Select(r => new StudentOfferingDto(
            r.Id, r.CourseId, r.Code, r.Title, r.AcademicYear, r.Term, r.StartDate, r.EndDate,
            EnrolmentStatuses.ToText(r.Status), r.Status == EnrolmentStatus.Completed,
            r.PassingGrade, r.WeekCount, OfferingWeekDto.For(r.StartDate, r.WeekCount))).ToList();
        return new PagedResult<StudentOfferingDto>(items, page, pageSize, total);
    }

    public async Task<PagedResult<StaffOfferingDto>> ListStaffOfferingsAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;

        // A valid TA or Lecturer course-scope row on the offering (a revoked or expired row is no link).
        var staffRows = from userRole in db.UserRoles.AsNoTracking()
                        join role in db.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                        where userRole.UserId == userId
                              && userRole.ScopeType == ScopeType.Course
                              && (role.Name == RoleNames.TA || role.Name == RoleNames.Lecturer)
                              && userRole.ValidFrom <= now
                              && (userRole.ValidUntil == null || userRole.ValidUntil > now)
                        select new { userRole.ScopeId, RoleName = role.Name };

        var query =
            from offering in db.CourseOfferings.AsNoTracking()
            join course in db.Courses.AsNoTracking() on offering.CourseId equals course.Id
            where staffRows.Any(s => s.ScopeId == offering.Id)
            select new { offering, course };

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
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

        var ids = rows.Select(r => r.Id).ToList();
        var roles = (await staffRows.Where(s => ids.Contains(s.ScopeId)).ToListAsync(cancellationToken))
            .GroupBy(s => s.ScopeId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(s => s.RoleName!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList());

        var items = rows.Select(r => new StaffOfferingDto(
            r.Id, r.CourseId, r.Code, r.Title, r.AcademicYear, r.Term, r.StartDate, r.EndDate,
            roles.TryGetValue(r.Id, out var held) ? held : [],
            r.PassingGrade, r.WeekCount, OfferingWeekDto.For(r.StartDate, r.WeekCount))).ToList();
        return new PagedResult<StaffOfferingDto>(items, page, pageSize, total);
    }
}
