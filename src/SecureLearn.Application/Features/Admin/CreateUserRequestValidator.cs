using FluentValidation;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Admin;

internal sealed class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(User.EmailMaxLength).EmailAddress();
        RuleFor(x => x.FullName).FullName();
        RuleFor(x => x.UniversityId).UniversityId().When(x => x.UniversityId is not null);
        RuleFor(x => x.DepartmentId).NotEqual(Guid.Empty).When(x => x.DepartmentId is not null);

        // The marker is optional; when present it must be Student, TA or Lecturer. CourseDirector / StudentsAdmin /
        // SystemAdmin are given through the role routes, never at creation.
        RuleFor(x => x.Role)
            .Must(role => role is not null && AdminRoles.Markers.Contains(role))
            .WithMessage("'Role' must be one of: Student, TA, Lecturer.")
            .When(x => x.Role is not null);
    }
}
