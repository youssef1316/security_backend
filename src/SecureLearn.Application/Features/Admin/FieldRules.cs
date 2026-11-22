using FluentValidation;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Admin;

/// <summary>Input rules shared by the create and update validators (allow-lists, not block-lists).</summary>
internal static class FieldRules
{
    public static IRuleBuilderOptions<T, string?> FullName<T>(this IRuleBuilder<T, string?> rule) =>
        rule.NotEmpty().MaximumLength(User.FullNameMaxLength)
            .Must(value => value is null || !value.Any(char.IsControl)).WithMessage("'{PropertyName}' must not contain control characters.");

    /// <summary>Letters, digits and . _ - only, 1 to 20 characters (the column is 20 long).</summary>
    public static IRuleBuilderOptions<T, string?> UniversityId<T>(this IRuleBuilder<T, string?> rule) =>
        rule.NotEmpty().MaximumLength(User.UniversityIdMaxLength)
            .Matches("^[A-Za-z0-9._-]+$").WithMessage("'{PropertyName}' may only contain letters, digits, '.', '_' and '-'.");
}
