using System.Text;

namespace SecureLearn.Application.Features.Uploads;

/// <summary>
/// Looks at the BYTES of a file, never at what the client claims. A renamed executable ("setup.exe" saved as "setup.pdf")
/// fails here because its first bytes are not <c>%PDF-</c>.
/// </summary>
public static class FileSignatureValidator
{
    /// <summary>How many leading bytes the storage keeps for <see cref="Matches"/> / <see cref="Detect"/>.</summary>
    public const int HeaderLength = 16;

    private static readonly byte[] Pdf = "%PDF-"u8.ToArray();
    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Elf = [0x7F, 0x45, 0x4C, 0x46];

    /// <summary>True when the header matches the signature of <paramref name="type"/>. Text files have no signature (see <see cref="IsValidUtf8TextAsync"/>).</summary>
    public static bool Matches(AllowedFileType type, ReadOnlySpan<byte> header)
    {
        ArgumentNullException.ThrowIfNull(type);
        return type.Signature switch
        {
            FileSignatureKind.Pdf => header.StartsWith(Pdf),
            FileSignatureKind.ZipContainer => header.StartsWith(Zip),
            FileSignatureKind.Png => header.StartsWith(Png),
            FileSignatureKind.Jpeg => header.StartsWith(Jpeg),
            FileSignatureKind.Utf8Text => true, // decided by the content scan, not by the first bytes
            _ => false,
        };
    }

    /// <summary>A label for what the bytes look like (for the audit row of a rejected upload; never the content).</summary>
    public static string Detect(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith(Pdf))
        {
            return "application/pdf";
        }

        if (header.StartsWith(Zip))
        {
            return "application/zip";
        }

        if (header.StartsWith(Png))
        {
            return "image/png";
        }

        if (header.StartsWith(Jpeg))
        {
            return "image/jpeg";
        }

        if (header.StartsWith("MZ"u8))
        {
            return "application/x-msdownload"; // Windows executable
        }

        if (header.StartsWith(Elf))
        {
            return "application/x-elf";
        }

        if (header.StartsWith("#!"u8))
        {
            return "text/x-script";
        }

        return "unknown";
    }

    /// <summary>
    /// True when the whole stream is valid UTF-8 (a BOM is fine) and contains no NUL byte. Reads in chunks, so a 25 MB text
    /// file never sits in memory. A multi-byte character split across two chunks is handled by the incremental decoder.
    /// </summary>
    public static async Task<bool> IsValidUtf8TextAsync(Stream content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);

        var decoder = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetDecoder();
        var buffer = new byte[64 * 1024];
        var chars = new char[buffer.Length + 4];
        try
        {
            int read;
            while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
            {
                if (buffer.AsSpan(0, read).Contains((byte)0))
                {
                    return false;
                }

                decoder.GetChars(buffer, 0, read, chars, 0, flush: false);
            }

            decoder.GetChars([], 0, 0, chars, 0, flush: true); // a truncated last character is invalid too
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }
}
