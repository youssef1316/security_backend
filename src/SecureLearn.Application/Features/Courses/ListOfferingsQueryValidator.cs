using FluentValidation;
using SecureLearn.Application.Common;

namespace SecureLearn.Application.Features.Courses;

internal sealed class ListOfferingsQueryValidator : AbstractValidator<ListOfferingsQuery>
{
    public ListOfferingsQueryValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, PagedResult<OfferingDto>.MaxPageSize);
    }
}
