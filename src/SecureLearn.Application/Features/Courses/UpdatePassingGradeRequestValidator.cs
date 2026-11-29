using FluentValidation;

namespace SecureLearn.Application.Features.Courses;

internal sealed class UpdatePassingGradeRequestValidator : AbstractValidator<UpdatePassingGradeRequest>
{
    public UpdatePassingGradeRequestValidator()
    {
        RuleFor(x => x.PassingGrade).NotNull();
        RuleFor(x => x.PassingGrade).Must(g => g is null || PassingGradeRules.IsValid(g.Value)).WithMessage(PassingGradeRules.Message);
    }
}
