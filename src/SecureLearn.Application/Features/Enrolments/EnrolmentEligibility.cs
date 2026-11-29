using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Features.Enrolments;

/// <summary>
/// The ONE definition of "this person may be a student on an offering" for the Students Admin enrolment (D68) and for the
/// automatic enrolment by department (D109).
/// </summary>
public static class EnrolmentEligibility
{
    /// <summary>Holds the global Student role and is not a Students Admin / System Admin (those have no academic access at all).</summary>
    public static bool HasStudentStanding(StudentTarget? target) =>
        target is not null
        && target.GlobalRoles.Contains(RoleNames.Student)
        && !target.GlobalRoles.Contains(RoleNames.StudentsAdmin)
        && !target.GlobalRoles.Contains(RoleNames.SystemAdmin);

    /// <summary>Active, not deleted (a deleted person is never found) and <see cref="HasStudentStanding"/>.</summary>
    public static bool IsEnrollable(StudentTarget? target) => target is { IsActive: true } && HasStudentStanding(target);
}
