using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Features.Admin;

/// <summary>
/// Which roles the System Admin may hand out, and where (guide section 11, proposal: "create accounts, assign CD, SA,
/// SysAdmin"). Two different sets:
/// <list type="bullet">
/// <item><see cref="Assignable"/>: what <c>POST/DELETE /api/admin/users/{id}/roles</c> may touch later (global scope).</item>
/// <item><see cref="CreatableBySystemAdmin"/>: what the System Admin may give as the global role when an account is created.</item>
/// </list>
/// TA and Student are NOT assignable through the role routes: they are given as a global marker at account creation, and
/// the course-scoped TA/Lecturer rights come only from the Course Director (S7). The Students Admin always creates the
/// Student marker and has no choice (D101); it never uses these sets.
/// </summary>
public static class AdminRoles
{
    /// <summary>Roles that <c>POST/DELETE /api/admin/users/{id}/roles</c> may touch (global scope). Lecturer is the global marker, with no department.</summary>
    public static readonly IReadOnlySet<string> Assignable =
        new HashSet<string>(StringComparer.Ordinal) { RoleNames.CourseDirector, RoleNames.Lecturer, RoleNames.StudentsAdmin, RoleNames.SystemAdmin };

    /// <summary>
    /// Roles the System Admin may give at <c>POST /api/admin/users</c> (the global role of the new account). CourseDirector needs a
    /// department and runs the D103 handover. StudentsAdmin and SystemAdmin are never given at creation.
    /// </summary>
    public static readonly IReadOnlySet<string> CreatableBySystemAdmin =
        new HashSet<string>(StringComparer.Ordinal) { RoleNames.Student, RoleNames.TA, RoleNames.Lecturer, RoleNames.CourseDirector };
}
