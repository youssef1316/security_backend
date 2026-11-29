using FluentValidation;

namespace SecureLearn.Application.Features.Assignments;

internal sealed class CreateAssignmentRequestValidator : AbstractValidator<CreateAssignmentRequest>
{
    public CreateAssignmentRequestValidator() =>
        AssignmentRules.Apply(this, x => x.Title, x => x.Instructions, x => x.DueAt, x => x.MaxMark, x => x.WeekNumber, x => x.IsGraded, x => x.WeightPercent);
}
