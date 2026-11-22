using System.Text;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using SecureLearn.Application.Features.Uploads;

namespace SecureLearn.Web.Uploads;

/// <summary>
/// Reads an upload straight from the request body, one part at a time, without model binding.
/// <para>Why not <c>IFormFile</c>? Form binding reads the whole body before the action starts, so a refused or oversized
/// upload could not be audited by the use case, and the file would first be buffered in the OS temp folder. Here the file
/// part is handed to the use case as a live stream: it is counted while it is written (<c>IFileStorage.StageAsync</c>) and the
/// declared <c>Content-Length</c> is never trusted. Text fields must come BEFORE the file part (what browsers and Flutter's
/// <c>MultipartRequest</c> do); anything after the file is refused by the use case. The parts are bounded: at most
/// <see cref="MaxFields"/> text fields of <see cref="MaxFieldChars"/> characters, headers at most 16 KB.</para>
/// </summary>
internal static class MultipartUploadReader
{
    private const int MaxFields = 8;
    private const int MaxFieldChars = 4096;
    private const int MaxBoundaryLength = 128;

    /// <summary>
    /// Raises the body limit of THIS request to the upload limit (the server default is much smaller, so ordinary JSON
    /// routes cannot take big bodies). The limit does not exist in the in-memory test server, where the byte counting in
    /// the storage is the guard.
    /// </summary>
    public static void ApplyBodyLimit(HttpContext context, long maxRequestBytes)
    {
        var feature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false })
        {
            feature.MaxRequestBodySize = maxRequestBytes;
        }
    }

    public static async Task<MultipartUpload> ReadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType)
            || !mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
            || HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value is not { Length: > 0 and <= MaxBoundaryLength } boundary)
        {
            return new MultipartUpload(fields, null);
        }

        var reader = new MultipartReader(boundary, request.Body)
        {
            HeadersCountLimit = 16,
            HeadersLengthLimit = 16 * 1024,
        };

        try
        {
            while (await reader.ReadNextSectionAsync(cancellationToken) is { } section)
            {
                if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition))
                {
                    continue; // a part without a content disposition carries nothing we know
                }

                if (disposition.FileName.HasValue || disposition.FileNameStar.HasValue)
                {
                    var clientName = (disposition.FileNameStar.HasValue ? disposition.FileNameStar : disposition.FileName).Value;
                    return new MultipartUpload(fields, new UploadedFile(
                        HeaderUtilities.RemoveQuotes(new Microsoft.Extensions.Primitives.StringSegment(clientName)).Value,
                        section.Body,
                        async ct => await HasMoreSectionsAsync(reader, ct)));
                }

                if (fields.Count >= MaxFields)
                {
                    return new MultipartUpload(fields, null);
                }

                var name = HeaderUtilities.RemoveQuotes(disposition.Name).Value;
                if (!string.IsNullOrEmpty(name))
                {
                    fields[name] = await ReadFieldAsync(section.Body, cancellationToken);
                }
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            // Malformed multipart (bad boundary, over-long headers, a body that ends before the closing boundary, for example an
            // empty multipart): the use case answers "send exactly one file".
            return new MultipartUpload(fields, null);
        }

        return new MultipartUpload(fields, null);
    }

    private static async Task<bool> HasMoreSectionsAsync(MultipartReader reader, CancellationToken cancellationToken)
    {
        try
        {
            return await reader.ReadNextSectionAsync(cancellationToken) is not null;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            return true; // trailing garbage counts as "more than one part"
        }
    }

    // Reads at most MaxFieldChars + 1 characters: a longer value is kept (cut) so the validator rejects it, memory stays bounded.
    private static async Task<string> ReadFieldAsync(Stream body, CancellationToken cancellationToken)
    {
        using var text = new StreamReader(body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
        var buffer = new char[MaxFieldChars + 1];
        var total = 0;
        int read;
        while (total < buffer.Length && (read = await text.ReadAsync(buffer.AsMemory(total, buffer.Length - total), cancellationToken)) > 0)
        {
            total += read;
        }

        return new string(buffer, 0, total);
    }
}
