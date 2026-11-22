using System.Text.Json;
using System.Text.Json.Nodes;

namespace SecureLearn.Infrastructure.Auditing;

/// <summary>
/// Cleans the stored <c>old_values</c> / <c>new_values</c> of an audit row before the System Admin report shows it.
/// Defence in depth over what the writer already did: rows of grade actions are cut in the database query itself (see
/// <see cref="IsGradeRow"/>), and here every property that looks like a secret (the writer's redactor list) or like a grade value
/// (<c>mark</c>, <c>feedback</c>, <c>grade</c>, <c>score</c> anywhere in the name) is removed, at any depth. Fail closed: a text
/// that is not valid JSON, or a value that is not an object, is not shown.
/// </summary>
internal static class AuditReadSanitizer
{
    private static readonly string[] GradeNameParts = ["mark", "feedback", "grade", "score"];

    /// <summary>Audit actions and entity types of grading. Used by the query to blank the value columns of those rows.</summary>
    public const string GradeActionPrefix = "grade.";

    public const string GradeEntityType = "grade";

    public static bool IsGradeRow(string action, string? entityType) =>
        action.StartsWith(GradeActionPrefix, StringComparison.Ordinal)
        || string.Equals(entityType, GradeEntityType, StringComparison.Ordinal);

    public static bool IsHiddenName(string name) =>
        AuditValues.IsSecretName(name) || GradeNameParts.Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase));

    /// <summary>The cleaned JSON object, or null when there is nothing safe to show.</summary>
    public static JsonNode? Clean(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(json) is JsonObject obj ? Strip(obj) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static JsonNode? Strip(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                var copy = new JsonObject();
                foreach (var (name, child) in obj)
                {
                    if (!IsHiddenName(name))
                    {
                        copy[name] = Strip(child);
                    }
                }

                return copy;
            case JsonArray array:
                var items = new JsonArray();
                foreach (var child in array)
                {
                    items.Add(Strip(child));
                }

                return items;
            default:
                return node?.DeepClone();
        }
    }
}
