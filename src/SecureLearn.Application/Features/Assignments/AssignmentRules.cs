using FluentValidation;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Assignments;

/// <summary>The field rules shared by the create and update validators (the domain re-checks the invariants).</summary>
internal static class AssignmentRules
{
    // A sanity window, not a business rule: it keeps absurd dates (year 0001 / 9999) out of reports and the UI.
    private static readonly DateTimeOffset EarliestDue = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset LatestDue = new(2100, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static void Apply<T>(
        AbstractValidator<T> validator,
        System.Linq.Expressions.Expression<Func<T, string?>> title,
        System.Linq.Expressions.Expression<Func<T, string?>> instructions,
        System.Linq.Expressions.Expression<Func<T, DateTimeOffset?>> dueAt,
        System.Linq.Expressions.Expression<Func<T, decimal?>> maxMark)
    {
        validator.RuleFor(title).NotEmpty().MaximumLength(Assignment.TitleMaxLength)
            .Must(t => t is null || !t.Any(char.IsControl)).WithMessage("'Title' must not contain control characters.");
        validator.RuleFor(instructions).MaximumLength(Assignment.InstructionsMaxLength)
            .Must(v => v is null || v.All(c => !char.IsControl(c) || c is '\n' or '\r' or '\t'))
            .WithMessage("'Instructions' must not contain control characters.");
        validator.RuleFor(dueAt).NotNull();
        // A null value is reported by NotNull above, so these two only judge a value that is present.
        validator.RuleFor(dueAt).Must(d => d is null || (d >= EarliestDue && d <= LatestDue))
            .WithMessage("'Due At' must be between the years 2000 and 2100.");
        validator.RuleFor(maxMark).NotNull();
        validator.RuleFor(maxMark).Must(m => m is null || (m > 0 && m <= Assignment.MaxMarkLimit && decimal.Round(m.Value, 2) == m))
            .WithMessage("'Max Mark' must be greater than 0, at most 999.99, with at most 2 decimals.");
    }
}
