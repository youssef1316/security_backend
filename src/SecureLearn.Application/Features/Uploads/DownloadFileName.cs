namespace SecureLearn.Application.Features.Uploads;

/// <summary>
/// The name a download is offered under (materials and submissions): the cleaned display name with the extension of the
/// STORED content type as its last part, so the name and the content always agree (a PDF stored under the name
/// <c>evil.exe</c> downloads as <c>evil.exe.pdf</c>).
/// </summary>
internal static class DownloadFileName
{
    public static string Build(string displayName, string contentType, string fallbackBaseName)
    {
        var extension = AllowedFileTypes.ExtensionForContentType(contentType) ?? string.Empty;
        var cleaned = FileNameSanitizer.Sanitize(displayName);
        var baseName = string.Equals(cleaned.Extension, extension, StringComparison.Ordinal) ? cleaned.BaseName : cleaned.DisplayName;
        if (baseName.Length == 0)
        {
            baseName = fallbackBaseName;
        }

        var room = Math.Max(1, FileNameSanitizer.MaxLength - extension.Length);
        if (baseName.Length > room)
        {
            baseName = baseName[..room];
        }

        return baseName + extension;
    }
}
