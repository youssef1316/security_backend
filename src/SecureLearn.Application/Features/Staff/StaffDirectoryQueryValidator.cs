using FluentValidation;
using SecureLearn.Application.Common;

namespace SecureLearn.Application.Features.Staff;

internal sealed class StaffDirectoryQueryValidator : AbstractValidator<StaffDirectoryQuery>
{
    public StaffDirectoryQueryValidator()
    {
        RuleFor(x => x.Role)
            .Must(role => role is null || StaffRoles.Assignable.Contains(role))
            .WithMessage("'Role' must be TA or Lecturer.");
        RuleFor(x => x.Q).MaximumLength(100)
            .Must(value => value is null || !value.Any(char.IsControl)).WithMessage("'Q' must not contain control characters.");
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, PagedResult<StaffDirectoryEntryDto>.MaxPageSize);
    }
}
