using FluentValidation;
using SecureLearn.Application.Common;

namespace SecureLearn.Application.Features.Enrolments;

internal sealed class ListEnrolmentsQueryValidator : AbstractValidator<ListEnrolmentsQuery>
{
    public ListEnrolmentsQueryValidator()
    {
        RuleFor(x => x.Status)
            .Must(status => status is null || EnrolmentStatuses.TryParse(status, out _))
            .WithMessage("'Status' must be one of: active, withdrawn, completed.");
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, PagedResult<EnrolmentDto>.MaxPageSize);
    }
}
