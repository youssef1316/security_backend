using FluentValidation;

namespace SecureLearn.Application.Features.Auth;

internal sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().MaximumLength(LoginRequestValidator.PasswordMaxLength);
        RuleFor(x => x.NewPassword).NotEmpty().MaximumLength(LoginRequestValidator.PasswordMaxLength);
        RuleFor(x => x.NewPassword)
            .NotEqual(x => x.CurrentPassword)
            .When(x => !string.IsNullOrEmpty(x.NewPassword))
            .WithMessage("The new password must be different from the current one.");
    }
}
