using FluentValidation;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Features.Admin;

internal sealed class AssignRoleRequestValidator : AbstractValidator<AssignRoleRequest>
{
    public AssignRoleRequestValidator()
    {
        // The allow-list is the rule: TA / Student (and unknown names) are refused with a 400.
        RuleFor(x => x.Role)
            .NotEmpty()
            .Must(role => role is not null && AdminRoles.Assignable.Contains(role))
            .WithMessage("'Role' must be one of: CourseDirector, Lecturer, StudentsAdmin, SystemAdmin.");

        // D103: a Course Director always belongs to a department (the handover is by department). Whether the department
        // exists is checked by the service against the database.
        RuleFor(x => x.DepartmentId)
            .Must(id => id is { } value && value != Guid.Empty)
            .WithMessage("'Department Id' is required for the CourseDirector role.")
            .When(x => x.Role == RoleNames.CourseDirector);

        // Any other assignable role (Lecturer, StudentsAdmin, SystemAdmin) has no department: refuse it instead of silently ignoring it.
        RuleFor(x => x.DepartmentId)
            .Null()
            .WithMessage("'Department Id' must be empty unless the role is CourseDirector.")
            .When(x => x.Role is not null && x.Role != RoleNames.CourseDirector && AdminRoles.Assignable.Contains(x.Role));
    }
}
