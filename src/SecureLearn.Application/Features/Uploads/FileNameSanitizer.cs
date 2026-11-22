using System.Globalization;
using System.Text;

namespace SecureLearn.Application.Features.Uploads;

/// <summary>
/// Cleans a client-supplied filename so it is safe to store and show: path parts removed (<c>../../x.pdf</c> becomes
/// <c>x.pdf</c>), control, bidirectional-override and other invisible characters removed, characters that are illegal in
/// file names replaced, length capped, the extension lower-cased and kept as the last part. The result is for DISPLAY only.
/// </summary>
public static class FileNameSanitizer
{
    public const int MaxLength = 255;

    /// <summary>Extensions that must not hide inside a name (<c>invoice.exe.pdf</c> is refused).</summary>
    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".bat", ".cmd", ".com", ".scr", ".msi", ".js", ".jse", ".vbs", ".vbe", ".wsf", ".ps1", ".sh",
        ".jar", ".php", ".asp", ".aspx", ".html", ".htm", ".svg", ".hta", ".lnk", ".reg", ".apk", ".app", ".py",
    };

    public static SanitizedFileName Sanitize(string? clientName)
    {
        var name = (clientName ?? string.Empty).Normalize(NormalizationForm.FormC);

        // Strip path parts: keep what follows the LAST / or \ (both are separators whatever the server OS).
        var cut = name.LastIndexOfAny(['/', '\\']);
        if (cut >= 0)
        {
            name = name[(cut + 1)..];
        }

        var builder = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            var category = char.GetUnicodeCategory(c);
            if (char.IsControl(c)
                || category is UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse
                    or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.OtherNotAssigned)
            {
                continue; // invisible or dangerous (for example U+202E, which can make "exe.fdp" look like "pdp.exe")
            }

            builder.Append(c is '<' or '>' or ':' or '"' or '|' or '?' or '*' ? '_' : c);
        }

        var cleaned = builder.ToString().Trim().TrimEnd('.', ' ');
        var extension = Path.GetExtension(cleaned).ToLowerInvariant();
        var baseName = extension.Length == 0 ? cleaned : cleaned[..^extension.Length];
        baseName = baseName.Trim().TrimEnd('.', ' ');

        // Inner extension check: every dot-separated part of the base name except the first is a possible hidden extension.
        var parts = baseName.Split('.');
        var dangerousInner = parts.Skip(1).Any(p => DangerousExtensions.Contains("." + p.Trim()));

        // Cap the total length, keeping the extension intact.
        var room = Math.Max(1, MaxLength - extension.Length);
        if (baseName.Length > room)
        {
            baseName = baseName[..room].TrimEnd('.', ' ');
        }

        return new SanitizedFileName(baseName, extension, dangerousInner);
    }
}
