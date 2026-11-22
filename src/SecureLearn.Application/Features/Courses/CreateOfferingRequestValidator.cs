using FluentValidation;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Courses;

internal sealed class CreateOfferingRequestValidator : AbstractValidator<CreateOfferingRequest>
{
    public CreateOfferingRequestValidator()
    {
        RuleFor(x => x.AcademicYear).NotEmpty()
            .Must(CourseOffering.IsValidAcademicYear).WithMessage("'Academic Year' must be consecutive years like 2025/26.");
        RuleFor(x => x.Term).NotEmpty().MaximumLength(CourseOffering.TermMaxLength)
            .Matches("^[A-Za-z0-9 ._-]+$").WithMessage("'Term' may only contain letters, digits, spaces, '.', '_' and '-'.");
        RuleFor(x => x.StartDate).NotNull();
        RuleFor(x => x.EndDate).NotNull();
        // A separate rule: a When() on the NotNull chain above would also switch NotNull off.
        RuleFor(x => x.EndDate)
            .GreaterThanOrEqualTo(x => x.StartDate)
            .When(x => x.StartDate is not null && x.EndDate is not null)
            .WithMessage("'End Date' must not be before 'Start Date'.");
    }
}
