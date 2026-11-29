using FluentValidation;

namespace SecureLearn.Application.Features.Assignments;

internal sealed class UpdateAssignmentRequestValidator : AbstractValidator<UpdateAssignmentRequest>
{
    public UpdateAssignmentRequestValidator() =>
        AssignmentRules.Apply(this, x => x.Title, x => x.Instructions, x => x.DueAt, x => x.MaxMark, x => x.WeekNumber, x => x.IsGraded, x => x.WeightPercent);
}
