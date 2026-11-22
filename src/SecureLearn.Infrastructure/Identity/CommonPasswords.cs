using System.Reflection;

namespace SecureLearn.Infrastructure.Identity;

/// <summary>
/// A small offline list of very common passwords (embedded resource, never downloaded). A password is rejected if it IS
/// one, if it is one with digits/symbols stuck on the ends or look-alike letters swapped in ("P@ssw0rd!2024"), or if it
/// contains an obvious fragment such as "password" or "qwerty".
/// </summary>
internal static class CommonPasswords
{
    private const string ResourceName = "SecureLearn.Infrastructure.Identity.common-passwords.txt";

    private static readonly Lazy<HashSet<string>> List = new(Load);

    // Fragments that make a password weak wherever they appear.
    private static readonly string[] BannedFragments =
        ["password", "qwerty", "letmein", "welcome", "iloveyou", "changeme", "admin123", "123456", "abcdef", "securelearn"];

    public static bool IsCommon(string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return false;
        }

        var lower = password.ToLowerInvariant();
        var unleeted = Unleet(lower);

        foreach (var candidate in new[] { lower, unleeted, TrimNonLetters(lower), TrimNonLetters(unleeted) })
        {
            if (candidate.Length > 0 && List.Value.Contains(candidate))
            {
                return true;
            }
        }

        foreach (var fragment in BannedFragments)
        {
            if (lower.Contains(fragment, StringComparison.Ordinal) || unleeted.Contains(fragment, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string Unleet(string text) =>
        string.Create(text.Length, text, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                span[i] = source[i] switch
                {
                    '@' or '4' => 'a',
                    '0' => 'o',
                    '1' or '!' or '|' => 'i',
                    '3' => 'e',
                    '5' or '$' => 's',
                    '7' => 't',
                    _ => source[i],
                };
            }
        });

    private static string TrimNonLetters(string text)
    {
        var start = 0;
        var end = text.Length;
        while (start < end && !char.IsLetter(text[start]))
        {
            start++;
        }

        while (end > start && !char.IsLetter(text[end - 1]))
        {
            end--;
        }

        return text[start..end];
    }

    private static HashSet<string> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("Embedded resource common-passwords.txt is missing.");
        using var reader = new StreamReader(stream);
        var set = new HashSet<string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            var word = line.Trim().ToLowerInvariant();
            if (word.Length > 0 && !word.StartsWith('#'))
            {
                set.Add(word);
            }
        }

        return set;
    }
}
