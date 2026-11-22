using FluentValidation;
using SecureLearn.Application.Common;

namespace SecureLearn.Application.Features.Enrolments;

internal sealed class StudentLookupQueryValidator : AbstractValidator<StudentLookupQuery>
{
    public StudentLookupQueryValidator()
    {
        RuleFor(x => x.Q).MaximumLength(100)
            .Must(value => value is null || !value.Any(char.IsControl)).WithMessage("'Q' must not contain control characters.");
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, PagedResult<StudentLookupEntryDto>.MaxPageSize);
    }
}
