using FluentValidation;

namespace SecureLearn.Application.Features.Staff;

internal sealed class AssignStaffRequestValidator : AbstractValidator<AssignStaffRequest>
{
    public AssignStaffRequestValidator()
    {
        RuleFor(x => x.UserId).NotNull().NotEqual(Guid.Empty);
        // The allow-list is the rule: CourseDirector / StudentsAdmin / SystemAdmin / Student / unknown names are refused with a 400.
        RuleFor(x => x.Role).NotEmpty()
            .Must(role => role is not null && StaffRoles.Assignable.Contains(role))
            .WithMessage("'Role' must be one of: TA, Lecturer.");
        // "In the future" needs the clock, so the service checks it (and tests can move the clock).
    }
}
