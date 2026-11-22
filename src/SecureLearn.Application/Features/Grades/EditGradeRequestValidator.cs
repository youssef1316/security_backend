using FluentValidation;

namespace SecureLearn.Application.Features.Grades;

internal sealed class EditGradeRequestValidator : AbstractValidator<EditGradeRequest>
{
    public EditGradeRequestValidator()
    {
        RuleFor(x => x.Mark).NotNull().When(x => x.Feedback is null).WithMessage("Send a 'mark', a 'feedback', or both.");
        GradeRules.Feedback(this, x => x.Feedback);
    }
}
