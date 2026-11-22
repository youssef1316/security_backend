using FluentValidation;

namespace SecureLearn.Application.Features.Admin;

internal sealed class UpdateUserRequestValidator : AbstractValidator<UpdateUserRequest>
{
    public UpdateUserRequestValidator()
    {
        RuleFor(x => x)
            .Must(x => x.FullName is not null || x.UniversityId is not null || x.DepartmentId is not null || x.IsActive is not null)
            .OverridePropertyName("body")
            .WithMessage("Send at least one field to change.");
        RuleFor(x => x.FullName).FullName().When(x => x.FullName is not null);
        RuleFor(x => x.UniversityId).UniversityId().When(x => x.UniversityId is not null);
        RuleFor(x => x.DepartmentId).NotEqual(Guid.Empty).When(x => x.DepartmentId is not null);
    }
}
