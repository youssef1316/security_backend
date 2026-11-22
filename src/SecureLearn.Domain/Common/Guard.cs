using System.Globalization;

namespace SecureLearn.Domain.Common;

/// <summary>Small input checks shared by the entities. Each failure throws a <see cref="Exceptions.DomainException"/> with a stable code.</summary>
internal static class Guard
{
    /// <summary>Trims the text; throws if it is empty or longer than <paramref name="maxLength"/>.</summary>
    public static string Required(string? value, int maxLength, string code)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new Exceptions.DomainException(code);
        }

        var trimmed = value.Trim();
        if (trimmed.Length > maxLength)
        {
            throw new Exceptions.DomainException(code);
        }

        return trimmed;
    }

    /// <summary>Like <see cref="Required"/>, but blank input becomes null.</summary>
    public static string? Optional(string? value, int maxLength, string code) =>
        string.IsNullOrWhiteSpace(value) ? null : Required(value, maxLength, code);

    public static Guid NotEmpty(Guid id, string code) =>
        id == Guid.Empty ? throw new Exceptions.DomainException(code) : id;

    /// <summary>Validates a 64-character hex hash and normalises it to lower case.</summary>
    public static string Sha256Hex(string? value, string code)
    {
        if (value is null || value.Length != 64)
        {
            throw new Exceptions.DomainException(code);
        }

        foreach (var c in value)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                throw new Exceptions.DomainException(code);
            }
        }

        return value.ToLower(CultureInfo.InvariantCulture);
    }

    /// <summary>Cuts untrusted text (e.g. a User-Agent header) to fit its column instead of failing the request.</summary>
    public static string? Truncate(string? value, int maxLength) =>
        value is null || value.Length <= maxLength ? value : value[..maxLength];
}
