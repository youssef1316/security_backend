using FluentValidation;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Courses;

internal sealed class CreateCourseRequestValidator : AbstractValidator<CreateCourseRequest>
{
    public CreateCourseRequestValidator()
    {
        // Letters, digits and . _ - only: a course code ends up in logs, URLs and reports, so keep it plain.
        RuleFor(x => x.Code).NotEmpty().MaximumLength(Course.CodeMaxLength)
            .Matches("^[A-Za-z0-9._-]+$").WithMessage("'Code' may only contain letters, digits, '.', '_' and '-'.");
        RuleFor(x => x.Title).NotEmpty().MaximumLength(Course.TitleMaxLength)
            .Must(CourseText.HasNoControlCharacters).WithMessage("'Title' must not contain control characters.");
        RuleFor(x => x.Credits).NotNull().InclusiveBetween(Course.MinCredits, Course.MaxCredits);
        RuleFor(x => x.Description).MaximumLength(Course.DescriptionMaxLength)
            .Must(value => value is null || value.All(c => !char.IsControl(c) || c is '\n' or '\r' or '\t'))
            .WithMessage("'Description' must not contain control characters.");
        RuleFor(x => x.DepartmentId).NotNull().NotEqual(Guid.Empty);
        RuleFor(x => x.ProgrammeId).NotEqual(Guid.Empty).When(x => x.ProgrammeId is not null);
    }
}
