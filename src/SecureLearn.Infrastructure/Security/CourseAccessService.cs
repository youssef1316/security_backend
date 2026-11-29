using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Security;

/// <summary>
/// Answers "may this user do this action on this offering?" from the database, never from role claims.
///
/// Step 1, links: which roles does the user hold ON THIS OFFERING right now?
///   TA / Lecturer  a <c>user_roles</c> row with scope = course, scope_id = this offering and a validity window that
///                  contains now (a revoked or expired row is no link).
///   CourseDirector <c>course_offerings.course_director_id</c> is the user AND a matching course-scope row is valid.
///   Student        an ACTIVE enrolment on this offering AND a valid global Student role: full student rights.
///                  A COMPLETED enrolment (with the same valid global Student role) is linked for ViewContent ONLY
///                  (read-only, D43). A withdrawn enrolment is no link.
///   The user must be active and not soft-deleted, and the offering must exist with a course that is not soft-deleted.
/// Step 2, matrix: is any linked role allowed to do the action? (<see cref="Matrix"/>, the only place it is written.)
///
/// Result: Allowed; Forbidden (linked, but the matrix says no); NotLinked (no link at all, so the API answers 404 and
/// does not reveal whether the offering exists). Students Admin and System Admin never get academic access: with no
/// link they get Forbidden (403) for every offering id, existing or not, so that answer leaks nothing either.
/// </summary>
internal sealed class CourseAccessService(AppDbContext db, IClock clock) : ICourseAccessService
{
    /// <summary>
    /// The privilege matrix (proposal Table 3, BACKEND_RULES.md section 8): for each action, the roles that may do it.
    /// "Student: own records only" is NOT part of this table: a student may submit (SubmitWork) and view content, but
    /// "own submission / published grade only" is checked by the use case that loads the record.
    /// </summary>
    internal static readonly IReadOnlyDictionary<CourseAction, IReadOnlySet<string>> Matrix =
        new Dictionary<CourseAction, IReadOnlySet<string>>
        {
            [CourseAction.ViewContent] = Roles(RoleNames.Student, RoleNames.TA, RoleNames.Lecturer),
            [CourseAction.UploadMaterial] = Roles(RoleNames.TA, RoleNames.Lecturer),
            [CourseAction.CreateAssignment] = Roles(RoleNames.TA, RoleNames.Lecturer),
            [CourseAction.SubmitWork] = Roles(RoleNames.Student),
            [CourseAction.ViewSubmissions] = Roles(RoleNames.TA, RoleNames.Lecturer, RoleNames.CourseDirector),
            [CourseAction.AssignGrade] = Roles(RoleNames.TA, RoleNames.Lecturer),
            [CourseAction.PublishGrade] = Roles(RoleNames.Lecturer),
            [CourseAction.EditGrade] = Roles(RoleNames.CourseDirector),
            [CourseAction.AssignStaff] = Roles(RoleNames.CourseDirector),
            [CourseAction.ManageAnnouncements] = Roles(RoleNames.TA, RoleNames.Lecturer),
            [CourseAction.ViewGradebook] = Roles(RoleNames.TA, RoleNames.Lecturer, RoleNames.CourseDirector),
        };

    /// <summary>
    /// What a student with a COMPLETED enrolment may still do on that offering (D43): read the content, nothing else.
    /// Kept apart from <see cref="Matrix"/> because it is a state of the enrolment, not a role.
    /// </summary>
    internal static readonly IReadOnlySet<CourseAction> CompletedStudentActions = new HashSet<CourseAction> { CourseAction.ViewContent };

    /// <summary>True when the matrix lets <paramref name="role"/> do <paramref name="action"/> (no database involved).</summary>
    internal static bool IsAllowed(string role, CourseAction action) =>
        Matrix.TryGetValue(action, out var roles) && roles.Contains(role);

    public async Task<CourseAccessDecision> CheckAsync(
        Guid userId, Guid offeringId, CourseAction action, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;

        var userUsable = await db.Users.AsNoTracking()
            .AnyAsync(u => u.Id == userId && u.IsActive && u.DeletedAt == null, cancellationToken);
        if (!userUsable)
        {
            return CourseAccessDecision.NotLinked;
        }

        // Every role row that is valid right now and could matter here: global rows, and rows for THIS offering only.
        var held = await (
                from userRole in db.UserRoles.AsNoTracking()
                join role in db.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                where userRole.UserId == userId
                      && userRole.ValidFrom <= now
                      && (userRole.ValidUntil == null || userRole.ValidUntil > now)
                      && (userRole.ScopeType == ScopeType.Global || userRole.ScopeId == offeringId)
                select new { role.Name, userRole.ScopeType })
            .ToListAsync(cancellationToken);

        var globalRoles = held.Where(r => r.ScopeType == ScopeType.Global && r.Name is not null).Select(r => r.Name!).ToHashSet(StringComparer.Ordinal);
        var courseRoles = held.Where(r => r.ScopeType == ScopeType.Course && r.Name is not null).Select(r => r.Name!).ToHashSet(StringComparer.Ordinal);

        var linked = new HashSet<string>(StringComparer.Ordinal);
        var completedStudent = false;

        // The join on courses applies the course soft-delete filter: an offering of a deleted course does not exist here.
        var directorId = await (
                from offering in db.CourseOfferings.AsNoTracking()
                join course in db.Courses.AsNoTracking() on offering.CourseId equals course.Id
                where offering.Id == offeringId
                select (Guid?)offering.CourseDirectorId)
            .FirstOrDefaultAsync(cancellationToken);

        if (directorId is not null)
        {
            if (courseRoles.Contains(RoleNames.TA))
            {
                linked.Add(RoleNames.TA);
            }

            if (courseRoles.Contains(RoleNames.Lecturer))
            {
                linked.Add(RoleNames.Lecturer);
            }

            // Both checks must pass: the offering names this user AND the role row exists and is valid.
            if (directorId == userId && courseRoles.Contains(RoleNames.CourseDirector))
            {
                linked.Add(RoleNames.CourseDirector);
            }

            if (globalRoles.Contains(RoleNames.Student))
            {
                var enrolment = await db.Enrolments.AsNoTracking()
                    .Where(e => e.StudentId == userId && e.OfferingId == offeringId)
                    .Select(e => (EnrolmentStatus?)e.Status)
                    .FirstOrDefaultAsync(cancellationToken);

                if (enrolment == EnrolmentStatus.Active)
                {
                    linked.Add(RoleNames.Student);
                }
                else if (enrolment == EnrolmentStatus.Completed)
                {
                    completedStudent = true; // linked, but read-only (D43)
                }
            }
        }

        if (linked.Any(role => IsAllowed(role, action)) || (completedStudent && CompletedStudentActions.Contains(action)))
        {
            return CourseAccessDecision.Allowed;
        }

        if (linked.Count > 0 || completedStudent)
        {
            return CourseAccessDecision.Forbidden;
        }

        // No link. System roles have no academic access at all: 403 for every id (so nothing about the id is revealed).
        return globalRoles.Contains(RoleNames.StudentsAdmin) || globalRoles.Contains(RoleNames.SystemAdmin)
            ? CourseAccessDecision.Forbidden
            : CourseAccessDecision.NotLinked;
    }

    private static HashSet<string> Roles(params string[] names) => new(names, StringComparer.Ordinal);
}
