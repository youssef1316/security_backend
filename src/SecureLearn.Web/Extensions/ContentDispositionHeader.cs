using System.Text;

namespace SecureLearn.Web.Extensions;

/// <summary>Builds a safe <c>Content-Disposition: attachment</c> value for a download (RFC 6266 / RFC 5987).</summary>
internal static class ContentDispositionHeader
{
    /// <summary>
    /// <c>attachment; filename="ascii_fallback.ext"; filename*=UTF-8''percent%20encoded.ext</c>. The name is expected to be
    /// sanitised already; this still never lets a quote, a backslash, a control character or a header break through.
    /// </summary>
    public static string Attachment(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);

        var fallback = new StringBuilder(fileName.Length);
        foreach (var c in fileName)
        {
            fallback.Append(c is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9') or '.' or '_' or '-' or ' ' ? c : '_');
        }

        var encoded = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(fileName))
        {
            // RFC 5987 attr-char: letters, digits and !#$&+-.^_`|~ stay; everything else is %XX.
            if (b is (>= (byte)'A' and <= (byte)'Z') or (>= (byte)'a' and <= (byte)'z') or (>= (byte)'0' and <= (byte)'9')
                or (byte)'!' or (byte)'#' or (byte)'$' or (byte)'&' or (byte)'+' or (byte)'-' or (byte)'.' or (byte)'^'
                or (byte)'_' or (byte)'`' or (byte)'|' or (byte)'~')
            {
                encoded.Append((char)b);
            }
            else
            {
                encoded.Append('%').Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        return $"attachment; filename=\"{fallback}\"; filename*=UTF-8''{encoded}";
    }
}
