using FluentValidation;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Grades;

/// <summary>Field rules shared by the two grade request validators. The mark's range and decimals are the domain's job.</summary>
internal static class GradeRules
{
    public static void Feedback<T>(AbstractValidator<T> validator, System.Linq.Expressions.Expression<Func<T, string?>> feedback) =>
        validator.RuleFor(feedback).MaximumLength(Grade.FeedbackMaxLength)
            .Must(v => v is null || v.All(c => !char.IsControl(c) || c is '\n' or '\r' or '\t'))
            .WithMessage("'Feedback' must not contain control characters.");
}
