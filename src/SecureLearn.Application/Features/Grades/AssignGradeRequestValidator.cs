using FluentValidation;

namespace SecureLearn.Application.Features.Grades;

internal sealed class AssignGradeRequestValidator : AbstractValidator<AssignGradeRequest>
{
    public AssignGradeRequestValidator()
    {
        RuleFor(x => x.Mark).NotNull();
        GradeRules.Feedback(this, x => x.Feedback);
    }
}
