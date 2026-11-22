using FluentValidation;

namespace SecureLearn.Application.Features.Auth;

internal sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    // 128 characters caps the work PBKDF2 does on attacker-sized input.
    public const int PasswordMaxLength = 128;

    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(256);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(PasswordMaxLength);
    }
}
