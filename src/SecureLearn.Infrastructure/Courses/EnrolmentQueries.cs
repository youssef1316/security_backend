using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Courses;

/// <summary>
/// The shared query building blocks of the enrolment rules, so the Students Admin lookup / D70 check
/// (<see cref="EnrolmentGateway"/>) and the automatic enrolment by department (<see cref="AutoEnrolmentGateway"/>, D109)
/// use the SAME definition of "an enrollable student" and "staff on an offering".
/// </summary>
internal static class EnrolmentQueries
{
    private static readonly string[] StaffRoleNames = [RoleNames.TA, RoleNames.Lecturer, RoleNames.CourseDirector];
    private static readonly string[] SystemRoleNames = [RoleNames.StudentsAdmin, RoleNames.SystemAdmin];

    /// <summary>
    /// Active people (the soft-delete filter hides deleted accounts) holding a valid GLOBAL Student role and no Students Admin /
    /// System Admin role: exactly the people a Students Admin enrolment accepts (D68).
    /// </summary>
    public static IQueryable<User> EnrollableStudents(AppDbContext db, DateTimeOffset now) =>
        db.Users.AsNoTracking().Where(u =>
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

    /// <summary>Valid course-scope TA / Lecturer / CourseDirector rows (the D44 / D70 "staff on an offering"). <c>ScopeId</c> is the offering.</summary>
    public static IQueryable<UserRole> StaffRows(AppDbContext db, DateTimeOffset now) =>
        db.UserRoles.AsNoTracking().Where(ur =>
            ur.ScopeType == ScopeType.Course
            && ur.ValidFrom <= now
            && (ur.ValidUntil == null || ur.ValidUntil > now)
            && db.Roles.Any(r => r.Id == ur.RoleId && StaffRoleNames.Contains(r.Name!)));
}
