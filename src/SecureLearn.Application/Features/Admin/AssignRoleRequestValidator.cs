using FluentValidation;

namespace SecureLearn.Application.Features.Admin;

internal sealed class AssignRoleRequestValidator : AbstractValidator<AssignRoleRequest>
{
    public AssignRoleRequestValidator()
    {
        // The allow-list is the rule: TA / Lecturer / Student (and unknown names) are refused with a 400.
        RuleFor(x => x.Role)
            .NotEmpty()
            .Must(role => role is not null && AdminRoles.Assignable.Contains(role))
            .WithMessage("'Role' must be one of: CourseDirector, StudentsAdmin, SystemAdmin.");
    }
}
