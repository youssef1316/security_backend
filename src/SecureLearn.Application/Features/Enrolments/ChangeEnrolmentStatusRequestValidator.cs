using FluentValidation;

namespace SecureLearn.Application.Features.Enrolments;

internal sealed class ChangeEnrolmentStatusRequestValidator : AbstractValidator<ChangeEnrolmentStatusRequest>
{
    public ChangeEnrolmentStatusRequestValidator() =>
        // An allow-list, not Enum.TryParse: numbers ("1") and other letter cases must not slip through.
        RuleFor(x => x.Status).NotEmpty()
            .Must(status => status is not null && EnrolmentStatuses.TryParse(status, out _))
            .WithMessage("'Status' must be one of: active, withdrawn, completed.");
}
