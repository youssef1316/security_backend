using FluentValidation;
using SecureLearn.Domain.Common;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Materials;

internal sealed class UploadMaterialRequestValidator : AbstractValidator<UploadMaterialRequest>
{
    public UploadMaterialRequestValidator()
    {
        RuleFor(x => x.Title).MaximumLength(CourseMaterial.TitleMaxLength)
            .Must(t => t is null || !t.Any(char.IsControl)).WithMessage("'Title' must not contain control characters.");
        RuleFor(x => x.Week).Must(w => w is null || Semester.IsValidWeek(w.Value))
            .WithMessage($"'Week' must be between 1 and {Semester.WeekCount}.");
    }
}
