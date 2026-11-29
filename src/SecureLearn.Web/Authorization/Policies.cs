using SecureLearn.Application.Abstractions;

namespace SecureLearn.Web.Authorization;

/// <summary>
/// Names of the authorization policies. Role policies are the COARSE first gate (the role claim in the session);
/// course-action policies decide per offering from the database.
/// </summary>
public static class Policies
{
    public const string Authenticated = nameof(Authenticated);
    public const string Student = nameof(Student);
    public const string CourseStaff = nameof(CourseStaff);       // TA or Lecturer
    public const string Lecturer = nameof(Lecturer);
    public const string CourseDirector = nameof(CourseDirector);
    public const string StudentsAdmin = nameof(StudentsAdmin);
    public const string SystemAdmin = nameof(SystemAdmin);
    public const string GradebookReader = nameof(GradebookReader);   // TA, Lecturer or CourseDirector: the read-only gradebook
    public const string DepartmentReader = nameof(DepartmentReader); // CourseDirector or SystemAdmin: the read-only departments list (D66)

    private const string CourseActionPrefix = "CourseAction:";

    /// <summary>The policy name for one course action, for example <c>CourseAction:UploadMaterial</c>.</summary>
    public static string ForAction(CourseAction action) => CourseActionPrefix + action;
}
