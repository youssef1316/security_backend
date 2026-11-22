using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SecureLearn.Infrastructure.Auditing;

/// <summary>
/// Turns the before/after field maps of an audit entry into the two JSON texts stored in <c>audit_logs</c>.
/// Two jobs: keep only the fields that CHANGED, and remove anything that looks like a secret (the redactor).
/// </summary>
internal static class AuditValues
{
    // A property whose name contains one of these (ignoring case, "_" and "-") never reaches the audit table.
    // Fail closed: "tokenCount" is dropped too. Guide section 13.2 lists password/token/hash/secret/stamp.
    private static readonly string[] SecretNameParts =
    [
        "password", "passwd", "token", "hash", "secret", "stamp", "ticket", "cookie", "credential", "connectionstring", "apikey",
    ];

    // Keeps one audit row small even if a caller passes a long free-text field.
    private const int MaxTextLength = 2000;

    private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };

    /// <summary>
    /// Create (no old values): all new fields. Delete (no new values): all old fields. Update: only the fields whose
    /// value differs (a field missing on one side counts as changed). Returns null for a side with nothing to store.
    /// </summary>
    public static (string? OldJson, string? NewJson) Build(
        IReadOnlyDictionary<string, object?>? oldValues, IReadOnlyDictionary<string, object?>? newValues)
    {
        var before = oldValues is null ? null : ToSafeNodes(oldValues);
        var after = newValues is null ? null : ToSafeNodes(newValues);

        if (before is not null && after is not null)
        {
            var changed = before.Keys.Union(after.Keys, StringComparer.Ordinal)
                .Where(key => HasChanged(before, after, key))
                .ToHashSet(StringComparer.Ordinal);
            before = before.Where(p => changed.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            after = after.Where(p => changed.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        }

        return (ToJson(before), ToJson(after));
    }

    // A field present on only one side counts as changed; otherwise compare the JSON values.
    private static bool HasChanged(Dictionary<string, JsonNode?> before, Dictionary<string, JsonNode?> after, string key)
    {
        var inBefore = before.TryGetValue(key, out var oldValue);
        var inAfter = after.TryGetValue(key, out var newValue);
        return inBefore != inAfter || !JsonNode.DeepEquals(oldValue, newValue);
    }

    /// <summary>True when a property name looks like it holds a secret.</summary>
    public static bool IsSecretName(string name)
    {
        var cleaned = name.Replace("_", string.Empty, StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);
        return SecretNameParts.Any(part => cleaned.Contains(part, StringComparison.OrdinalIgnoreCase));
    }

    private static Dictionary<string, JsonNode?> ToSafeNodes(IReadOnlyDictionary<string, object?> values)
    {
        var result = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var (key, value) in values)
        {
            if (IsSecretName(key))
            {
                continue;
            }

            result[key] = Sanitize(JsonSerializer.SerializeToNode(value, Options));
        }

        return result;
    }

    // Walks nested objects/arrays: drops secret-named properties at any depth and cuts very long texts.
    private static JsonNode? Sanitize(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                var copy = new JsonObject();
                foreach (var (name, child) in obj)
                {
                    if (!IsSecretName(name))
                    {
                        copy[name] = Sanitize(child);
                    }
                }

                return copy;
            case JsonArray array:
                var items = new JsonArray();
                foreach (var child in array)
                {
                    items.Add(Sanitize(child));
                }

                return items;
            case JsonValue value when value.TryGetValue<string>(out var text) && text.Length > MaxTextLength:
                return JsonValue.Create(text[..MaxTextLength]);
            default:
                return node?.DeepClone();
        }
    }

    private static string? ToJson(Dictionary<string, JsonNode?>? nodes)
    {
        if (nodes is null or { Count: 0 })
        {
            return null;
        }

        var obj = new JsonObject();
        foreach (var (key, value) in nodes)
        {
            obj[key] = value;
        }

        return obj.ToJsonString();
    }
}
