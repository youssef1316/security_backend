namespace SecureLearn.Infrastructure.Persistence;

internal static class LikePattern
{
    /// <summary>Escapes <c>\</c>, <c>%</c> and <c>_</c> so user text is matched literally (use with the escape character <c>\</c>).</summary>
    public static string Escape(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}
