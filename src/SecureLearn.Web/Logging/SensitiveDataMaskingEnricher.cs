using System.Text.RegularExpressions;
using Serilog.Core;
using Serilog.Events;

namespace SecureLearn.Web.Logging;

/// <summary>
/// Safety net for the logs: blanks out any logged property whose NAME looks sensitive (password, token, cookie,
/// connection string, ...) and masks <c>password=...</c>/<c>token=...</c>/session-cookie fragments inside logged
/// strings. It works on structured values too (<c>{@Request}</c>), so a DTO with a Password property is safe even
/// if someone logs the whole object. It is a net, not a licence: code must still avoid logging secrets
/// (BACKEND_RULES.md section 11).
/// </summary>
internal sealed partial class SensitiveDataMaskingEnricher : ILogEventEnricher
{
    internal const string Redacted = "[REDACTED]";

    // Substrings (case-insensitive). "hash" also covers PasswordHash and TicketKeyHash; "stamp" the security stamp.
    private static readonly string[] SensitiveNameParts =
    [
        "password", "passwd", "pwd", "secret", "token", "cookie", "authorization", "apikey", "api_key",
        "connectionstring", "connstr", "antiforgery", "xsrf", "csrf", "activation", "hash", "stamp", "ticket", "credential",
    ];

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        // Copy first: we update the dictionary while walking it.
        foreach (var property in logEvent.Properties.ToArray())
        {
            var masked = IsSensitiveName(property.Key) ? new ScalarValue(Redacted) : Mask(property.Value);
            if (!ReferenceEquals(masked, property.Value))
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(property.Key, masked));
            }
        }
    }

    internal static bool IsSensitiveName(string name)
    {
        foreach (var part in SensitiveNameParts)
        {
            if (name.Contains(part, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Masks key=value secrets inside a free-text string (connection strings, query strings, cookie headers).</summary>
    internal static string MaskText(string text)
    {
        var masked = KeyValueSecret().Replace(text, "$1=" + Redacted);
        masked = SessionCookie().Replace(masked, "$1=" + Redacted);
        return BearerToken().Replace(masked, "Bearer " + Redacted);
    }

    private static LogEventPropertyValue Mask(LogEventPropertyValue value)
    {
        switch (value)
        {
            case ScalarValue { Value: string text }:
                var maskedText = MaskText(text);
                return maskedText == text ? value : new ScalarValue(maskedText);

            case StructureValue structure:
                return new StructureValue(
                    structure.Properties.Select(p => new LogEventProperty(p.Name, IsSensitiveName(p.Name) ? new ScalarValue(Redacted) : Mask(p.Value))),
                    structure.TypeTag);

            case DictionaryValue dictionary:
                return new DictionaryValue(
                    dictionary.Elements.Select(e => new KeyValuePair<ScalarValue, LogEventPropertyValue>(
                        e.Key,
                        e.Key.Value is string key && IsSensitiveName(key) ? new ScalarValue(Redacted) : Mask(e.Value))));

            case SequenceValue sequence:
                return new SequenceValue(sequence.Elements.Select(Mask));

            default:
                return value;
        }
    }

    // password=..., pwd=..., secret=..., token=..., api-key=... up to the next ; & or whitespace.
    [GeneratedRegex(@"\b(password|passwd|pwd|secret|token|api[_-]?key)\s*=\s*[^;&\s]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KeyValueSecret();

    // Our own cookies, e.g. __Host-lms_session=abc; __Host-lms_af=xyz
    [GeneratedRegex(@"(__Host-lms_\w+)=[^;\s]+", RegexOptions.CultureInvariant)]
    private static partial Regex SessionCookie();

    [GeneratedRegex(@"\bBearer\s+[A-Za-z0-9._~+/=-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerToken();
}
