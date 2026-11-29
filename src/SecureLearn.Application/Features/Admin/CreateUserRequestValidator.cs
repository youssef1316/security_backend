using FluentValidation;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Admin;

internal sealed class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(User.EmailMaxLength).EmailAddress();
        RuleFor(x => x.FullName).FullName();
        RuleFor(x => x.UniversityId).UniversityId().When(x => x.UniversityId is not null);

        // The role is optional; when present it must be Student, TA, Lecturer or CourseDirector. StudentsAdmin / SystemAdmin
        // are given through the role routes, never at creation.
        RuleFor(x => x.Role)
            .Must(role => role is not null && AdminRoles.CreatableBySystemAdmin.Contains(role))
            .WithMessage("'Role' must be one of: Student, TA, Lecturer, CourseDirector.")
            .When(x => x.Role is not null);

        // D103: a Course Director always belongs to a department (the handover is by department). Whether the department
        // exists is checked by the service against the database. For every other role the department is optional.
        RuleFor(x => x.DepartmentId)
            .Must(id => id is { } value && value != Guid.Empty)
            .WithMessage("'Department Id' is required for the CourseDirector role.")
            .When(x => x.Role == RoleNames.CourseDirector);
        RuleFor(x => x.DepartmentId).NotEqual(Guid.Empty).When(x => x.DepartmentId is not null && x.Role != RoleNames.CourseDirector);
    }
}
