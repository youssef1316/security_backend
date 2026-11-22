namespace SecureLearn.Application.Features.Uploads;

/// <summary>The allow-list of the guide (section 12): .pdf .docx .pptx .xlsx .zip .txt .png .jpg. Nothing else is accepted.</summary>
public static class AllowedFileTypes
{
    private static readonly Dictionary<string, AllowedFileType> ByExtension = new[]
    {
        new AllowedFileType(".pdf", "application/pdf", FileSignatureKind.Pdf),
        new AllowedFileType(".docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", FileSignatureKind.ZipContainer),
        new AllowedFileType(".pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation", FileSignatureKind.ZipContainer),
        new AllowedFileType(".xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", FileSignatureKind.ZipContainer),
        new AllowedFileType(".zip", "application/zip", FileSignatureKind.ZipContainer),
        new AllowedFileType(".txt", "text/plain; charset=utf-8", FileSignatureKind.Utf8Text),
        new AllowedFileType(".png", "image/png", FileSignatureKind.Png),
        new AllowedFileType(".jpg", "image/jpeg", FileSignatureKind.Jpeg),
    }.ToDictionary(t => t.Extension, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyCollection<string> Extensions => ByExtension.Keys;

    /// <summary>The type for a ".ext" (case-insensitive), or null when the extension is not allowed.</summary>
    public static AllowedFileType? ForExtension(string? extension) =>
        extension is not null && ByExtension.TryGetValue(extension, out var type) ? type : null;

    /// <summary>The extension (with the dot) we stored for a content type, used to build a consistent download name.</summary>
    public static string? ExtensionForContentType(string contentType) =>
        ByExtension.Values.FirstOrDefault(t => string.Equals(t.ContentType, contentType, StringComparison.OrdinalIgnoreCase))?.Extension;
}
