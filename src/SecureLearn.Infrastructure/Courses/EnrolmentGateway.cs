using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Enrolments;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Courses;

/// <summary>
/// Offering / student lookups and enrolments behind <see cref="IEnrolmentGateway"/>. Reads are <c>AsNoTracking</c>
/// projections that never select email, hash, stamp or any account state beyond what the port names.
/// </summary>
internal sealed class EnrolmentGateway(AppDbContext db, IClock clock) : IEnrolmentGateway
{
    private static readonly string[] StaffRoleNames = [RoleNames.TA, RoleNames.Lecturer, RoleNames.CourseDirector];
    private static readonly string[] SystemRoleNames = [RoleNames.StudentsAdmin, RoleNames.SystemAdmin];

    public Task LockOfferingMembershipAsync(Guid offeringId, CancellationToken cancellationToken) =>
        OfferingMembershipLock.AcquireAsync(db, offeringId, cancellationToken);

    public async Task<PagedResult<StudentsAdminOfferingDto>> ListOfferingsAsync(int page, int pageSize, CancellationToken cancellationToken)
    {
        // The join on courses applies the soft-delete filter: offerings of a deleted course are not listed.
        var query =
            from offering in db.CourseOfferings.AsNoTracking()
            join course in db.Courses.AsNoTracking() on offering.CourseId equals course.Id
            select new { offering, course };

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(x => x.offering.AcademicYear).ThenBy(x => x.course.Code).ThenBy(x => x.offering.Term).ThenBy(x => x.offering.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new StudentsAdminOfferingDto(x.offering.Id, x.course.Code, x.course.Title, x.offering.AcademicYear, x.offering.Term))
            .ToListAsync(cancellationToken);
        return new PagedResult<StudentsAdminOfferingDto>(items, page, pageSize, total);
    }

    public Task<bool> OfferingExistsAsync(Guid offeringId, CancellationToken cancellationToken) =>
        (from offering in db.CourseOfferings.AsNoTracking()
         join course in db.Courses.AsNoTracking() on offering.CourseId equals course.Id
         where offering.Id == offeringId
         select offering.Id).AnyAsync(cancellationToken);

    public async Task<PagedResult<StudentLookupEntryDto>> SearchStudentsAsync(string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;

        // Active people holding a valid GLOBAL Student role and no Students Admin / System Admin role (the same people
        // POST .../enrolments accepts). The soft-delete filter hides deleted accounts.
        var query = db.Users.AsNoTracking().Where(u =>
            u.IsActive
            && db.UserRoles.Any(ur => ur.UserId == u.Id
                                      && ur.ScopeType == ScopeType.Global
                                      && ur.ValidFrom <= now
                                      && (ur.ValidUntil == null || ur.ValidUntil > now)
                                      && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == RoleNames.Student))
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
            .Select(u => new StudentLookupEntryDto(u.Id, u.FullName, u.UniversityId))
            .ToListAsync(cancellationToken);
        return new PagedResult<StudentLookupEntryDto>(items, page, pageSize, total);
    }

    public async Task<StudentTarget?> FindTargetAsync(Guid userId, CancellationToken cancellationToken)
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

        return new StudentTarget(
            user.Id, user.FullName, user.UniversityId, user.IsActive,
            roles.Where(r => r is not null).Select(r => r!).ToHashSet(StringComparer.Ordinal));
    }

    public Task<bool> HasStaffRoleAsync(Guid userId, Guid offeringId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        return (from userRole in db.UserRoles.AsNoTracking()
                join role in db.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                where userRole.UserId == userId
                      && userRole.ScopeType == ScopeType.Course
                      && userRole.ScopeId == offeringId
                      && StaffRoleNames.Contains(role.Name!)
                      && userRole.ValidFrom <= now
                      && (userRole.ValidUntil == null || userRole.ValidUntil > now)
                select userRole.UserId).AnyAsync(cancellationToken);
    }

    public Task<bool> EnrolmentExistsAsync(Guid studentId, Guid offeringId, CancellationToken cancellationToken) =>
        db.Enrolments.AsNoTracking().AnyAsync(e => e.StudentId == studentId && e.OfferingId == offeringId, cancellationToken);

    public void AddEnrolment(Enrolment enrolment) => db.Enrolments.Add(enrolment);

    public Task<Guid?> FindEnrolmentOfferingAsync(Guid enrolmentId, CancellationToken cancellationToken) =>
        db.Enrolments.AsNoTracking().Where(e => e.Id == enrolmentId).Select(e => (Guid?)e.OfferingId).FirstOrDefaultAsync(cancellationToken);

    public Task<Enrolment?> FindEnrolmentAsync(Guid enrolmentId, CancellationToken cancellationToken) =>
        db.Enrolments.FirstOrDefaultAsync(e => e.Id == enrolmentId, cancellationToken);

    public async Task<EnrolmentDto?> GetEnrolmentAsync(Guid enrolmentId, CancellationToken cancellationToken)
    {
        var row = await Rows(db.Enrolments.AsNoTracking().Where(e => e.Id == enrolmentId)).FirstOrDefaultAsync(cancellationToken);
        return row is null ? null : ToDto(row);
    }

    public async Task<PagedResult<EnrolmentDto>> ListEnrolmentsAsync(
        Guid offeringId, EnrolmentStatus? status, int page, int pageSize, CancellationToken cancellationToken)
    {
        var enrolments = db.Enrolments.AsNoTracking().Where(e => e.OfferingId == offeringId);
        if (status is { } wanted)
        {
            enrolments = enrolments.Where(e => e.Status == wanted);
        }

        // The join on users applies the soft-delete filter; email and every other account column stay out of the projection.
        var query = Rows(enrolments);
        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderBy(x => x.FullName).ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken);
        return new PagedResult<EnrolmentDto>(rows.Select(ToDto).ToList(), page, pageSize, total);
    }

    private IQueryable<EnrolmentRow> Rows(IQueryable<Enrolment> enrolments) =>
        from enrolment in enrolments
        join user in db.Users.AsNoTracking() on enrolment.StudentId equals user.Id
        select new EnrolmentRow
        {
            Id = enrolment.Id,
            OfferingId = enrolment.OfferingId,
            StudentId = enrolment.StudentId,
            FullName = user.FullName,
            UniversityId = user.UniversityId,
            Status = enrolment.Status,
            EnrolledAt = enrolment.EnrolledAt,
        };

    private static EnrolmentDto ToDto(EnrolmentRow row) =>
        new(row.Id, row.OfferingId, row.StudentId, row.FullName, row.UniversityId, EnrolmentStatuses.ToText(row.Status), row.EnrolledAt);

    private sealed class EnrolmentRow
    {
        public Guid Id { get; init; }
        public Guid OfferingId { get; init; }
        public Guid StudentId { get; init; }
        public string FullName { get; init; } = string.Empty;
        public string? UniversityId { get; init; }
        public EnrolmentStatus Status { get; init; }
        public DateTimeOffset EnrolledAt { get; init; }
    }
}
