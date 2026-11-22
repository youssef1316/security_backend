using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Features.Admin;

/// <summary>
/// Which roles the System Admin may hand out, and where (guide section 11, proposal: "create accounts, assign CD, SA,
/// SysAdmin"). TA / Lecturer / Student are NOT assignable through the role routes: they are given as a global marker at
/// account creation, and the course-scoped TA/Lecturer rights come only from the Course Director (S7).
/// </summary>
public static class AdminRoles
{
    /// <summary>Roles that <c>POST/DELETE /api/admin/users/{id}/roles</c> may touch (global scope).</summary>
    public static readonly IReadOnlySet<string> Assignable =
        new HashSet<string>(StringComparer.Ordinal) { RoleNames.CourseDirector, RoleNames.StudentsAdmin, RoleNames.SystemAdmin };

    /// <summary>Roles that may be given as the global marker when an account is created.</summary>
    public static readonly IReadOnlySet<string> Markers =
        new HashSet<string>(StringComparer.Ordinal) { RoleNames.Student, RoleNames.TA, RoleNames.Lecturer };
}
