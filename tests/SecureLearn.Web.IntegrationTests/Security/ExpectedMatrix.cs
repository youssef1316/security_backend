using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Web.IntegrationTests.Security;

/// <summary>
/// The privilege matrix written out a SECOND time, by hand, from BACKEND_RULES.md section 8 (proposal Table 3).
/// The tests compare the service against this copy, so a typo in the real dictionary cannot hide.
/// "Student: own records" cells (View submitted work: O) are not in the course-action table: see CourseAccessService.
/// </summary>
internal static class ExpectedMatrix
{
    public static readonly CourseAction[] AllActions = Enum.GetValues<CourseAction>();

    /// <summary>The four roles that can be linked to an offering.</summary>
    public static readonly string[] LinkableRoles = [RoleNames.Student, RoleNames.TA, RoleNames.Lecturer, RoleNames.CourseDirector];

    private static readonly Dictionary<string, CourseAction[]> AllowedByRole = new()
    {
        [RoleNames.Student] = [CourseAction.ViewContent, CourseAction.SubmitWork],
        [RoleNames.TA] =
        [
            CourseAction.ViewContent, CourseAction.UploadMaterial, CourseAction.CreateAssignment,
            CourseAction.ViewSubmissions, CourseAction.AssignGrade, CourseAction.ManageAnnouncements, CourseAction.ViewGradebook,
        ],
        [RoleNames.Lecturer] =
        [
            CourseAction.ViewContent, CourseAction.UploadMaterial, CourseAction.CreateAssignment,
            CourseAction.ViewSubmissions, CourseAction.AssignGrade, CourseAction.PublishGrade, CourseAction.ManageAnnouncements, CourseAction.ViewGradebook,
        ],
        [RoleNames.CourseDirector] = [CourseAction.ViewSubmissions, CourseAction.EditGrade, CourseAction.AssignStaff, CourseAction.ViewGradebook],
        [RoleNames.StudentsAdmin] = [],
        [RoleNames.SystemAdmin] = [],
    };

    public static bool Allows(string role, CourseAction action) => AllowedByRole[role].Contains(action);

    /// <summary>D43: a student whose enrolment is COMPLETED keeps read-only access (ViewContent) and nothing else.</summary>
    public static CourseAccessDecision ForCompletedStudent(CourseAction action) =>
        action == CourseAction.ViewContent ? CourseAccessDecision.Allowed : CourseAccessDecision.Forbidden;

    /// <summary>What the service must answer for a user who IS linked to the offering with this one role.</summary>
    public static CourseAccessDecision ForLinkedRole(string role, CourseAction action) =>
        Allows(role, action) ? CourseAccessDecision.Allowed : CourseAccessDecision.Forbidden;
}
