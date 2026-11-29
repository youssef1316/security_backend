using FluentValidation;

namespace SecureLearn.Application.Features.Materials;

internal sealed class SetMaterialVisibilityRequestValidator : AbstractValidator<SetMaterialVisibilityRequest>
{
    public SetMaterialVisibilityRequestValidator() => RuleFor(x => x.Hidden).NotNull();
}
