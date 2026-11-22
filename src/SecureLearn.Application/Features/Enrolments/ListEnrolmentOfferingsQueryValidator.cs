using FluentValidation;
using SecureLearn.Application.Common;

namespace SecureLearn.Application.Features.Enrolments;

internal sealed class ListEnrolmentOfferingsQueryValidator : AbstractValidator<ListEnrolmentOfferingsQuery>
{
    public ListEnrolmentOfferingsQueryValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, PagedResult<StudentsAdminOfferingDto>.MaxPageSize);
    }
}
