namespace SecureLearn.Application.Features.Uploads;

/// <summary>
/// A client filename after cleaning. <see cref="BaseName"/> has no extension, <see cref="Extension"/> is lower case with the
/// dot (or empty). <see cref="DangerousInnerExtension"/> is true for names such as <c>report.exe.pdf</c>.
/// For display only: it is never used in a path.
/// </summary>
public sealed record SanitizedFileName(string BaseName, string Extension, bool DangerousInnerExtension)
{
    public string DisplayName => BaseName + Extension;
}
