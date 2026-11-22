using System.Net;
using FluentValidation;
using SecureLearn.Application.Common;

namespace SecureLearn.Application.Features.Security;

/// <summary>Input rules shared by the report query validators (allow-lists, not block-lists).</summary>
internal static class ReportFilters
{
    public const int ActionMaxLength = 64;
    public const int EmailMaxLength = 256;

    /// <summary>An IP address in text form, or null when the text is not one. Plain addresses only (no ports, no scope ids, no lone numbers).</summary>
    public static IPAddress? ParseIp(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim();
        if (trimmed.Length > 45 || !(trimmed.Contains('.', StringComparison.Ordinal) || trimmed.Contains(':', StringComparison.Ordinal))
            || trimmed.Contains('%', StringComparison.Ordinal) || trimmed.Contains('/', StringComparison.Ordinal))
        {
            return null;
        }

        return IPAddress.TryParse(trimmed, out var ip) ? ip : null;
    }

    public static IRuleBuilderOptions<T, string?> Ip<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(value => string.IsNullOrWhiteSpace(value) || ParseIp(value) is not null)
            .WithMessage("'{PropertyName}' must be an IPv4 or IPv6 address.");

    /// <summary>An action or entity type name such as <c>access.denied</c>: lower-case letters, digits and . _ - only.</summary>
    public static IRuleBuilderOptions<T, string?> Token<T>(this IRuleBuilder<T, string?> rule) =>
        rule.MaximumLength(ActionMaxLength)
            .Matches("^[A-Za-z0-9._-]*$").WithMessage("'{PropertyName}' may only contain letters, digits, '.', '_' and '-'.");

    public static IRuleBuilderOptions<T, string?> Text<T>(this IRuleBuilder<T, string?> rule, int maxLength) =>
        rule.MaximumLength(maxLength)
            .Must(value => value is null || !value.Any(char.IsControl)).WithMessage("'{PropertyName}' must not contain control characters.");

    public static IRuleBuilderOptions<T, int> PageNumber<T>(this IRuleBuilder<T, int> rule) => rule.InclusiveBetween(1, 100_000);

    public static IRuleBuilderOptions<T, int> PageSize<T>(this IRuleBuilder<T, int> rule) =>
        rule.InclusiveBetween(1, PagedResult<object>.MaxPageSize);

    /// <summary>Runs <see cref="ReportWindow.Resolve"/> and copies its field errors to the validator.</summary>
    public static void CheckWindow<T>(ValidationContext<T> context, string? from, string? to, DateTimeOffset now)
    {
        var window = ReportWindow.Resolve(from, to, now);
        if (window.IsSuccess)
        {
            return;
        }

        foreach (var (field, messages) in window.Error!.Fields ?? new Dictionary<string, string[]>())
        {
            foreach (var message in messages)
            {
                context.AddFailure(field, message);
            }
        }
    }
}
