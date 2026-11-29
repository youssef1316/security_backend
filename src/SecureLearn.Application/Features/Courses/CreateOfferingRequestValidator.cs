using FluentValidation;
using SecureLearn.Domain.Common;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Courses;

internal sealed class CreateOfferingRequestValidator : AbstractValidator<CreateOfferingRequest>
{
    public CreateOfferingRequestValidator()
    {
        RuleFor(x => x.AcademicYear).NotEmpty()
            .Must(CourseOffering.IsValidAcademicYear).WithMessage("'Academic Year' must be consecutive years like 2025/26.");
        // Allow-list: exactly the two fixed semesters (their dates are calculated, so no free text is accepted).
        RuleFor(x => x.Term).NotEmpty()
            .Must(term => Semester.IsValid(term?.Trim())).WithMessage($"'Term' must be '{Semester.Semester1}' or '{Semester.Semester2}'.");
        RuleFor(x => x.PassingGrade).Must(g => g is null || PassingGradeRules.IsValid(g.Value)).WithMessage(PassingGradeRules.Message);
    }
}
