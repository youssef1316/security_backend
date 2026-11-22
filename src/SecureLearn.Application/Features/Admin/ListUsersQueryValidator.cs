using FluentValidation;
using SecureLearn.Application.Common;

namespace SecureLearn.Application.Features.Admin;

internal sealed class ListUsersQueryValidator : AbstractValidator<ListUsersQuery>
{
    public ListUsersQueryValidator()
    {
        RuleFor(x => x.Q).MaximumLength(100)
            .Must(value => value is null || !value.Any(char.IsControl)).WithMessage("'Q' must not contain control characters.");
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, PagedResult<AdminUserDto>.MaxPageSize);
    }
}
