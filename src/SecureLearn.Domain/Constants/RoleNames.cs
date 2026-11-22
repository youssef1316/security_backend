namespace SecureLearn.Domain.Constants;

/// <summary>The six fixed roles of the system (proposal section on roles). No other role may be invented.</summary>
public static class RoleNames
{
    public const string Student = "Student";
    public const string TA = "TA";
    public const string Lecturer = "Lecturer";
    public const string CourseDirector = "CourseDirector";
    public const string StudentsAdmin = "StudentsAdmin";
    public const string SystemAdmin = "SystemAdmin";

    public static readonly IReadOnlySet<string> All =
        new HashSet<string> { Student, TA, Lecturer, CourseDirector, StudentsAdmin, SystemAdmin };

    // Roles whose assignment is restricted (roles.is_privileged = true)
    public static readonly IReadOnlySet<string> Privileged =
        new HashSet<string> { Lecturer, CourseDirector, StudentsAdmin, SystemAdmin };
}
