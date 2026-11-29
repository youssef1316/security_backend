using FluentValidation;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Admin;

internal sealed class CreateStudentAccountRequestValidator : AbstractValidator<CreateStudentAccountRequest>
{
    public CreateStudentAccountRequestValidator()
    {
        // Same field rules as CreateUserRequestValidator, minus the role.
        RuleFor(x => x.Email).NotEmpty().MaximumLength(User.EmailMaxLength).EmailAddress();
        RuleFor(x => x.FullName).FullName();
        RuleFor(x => x.UniversityId).UniversityId().When(x => x.UniversityId is not null);
        RuleFor(x => x.DepartmentId).NotEqual(Guid.Empty).When(x => x.DepartmentId is not null);
    }
}
