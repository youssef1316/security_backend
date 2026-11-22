namespace SecureLearn.Application.Features.Uploads;

/// <summary>The byte pattern a file of a given type must start with.</summary>
public enum FileSignatureKind
{
    Pdf,
    ZipContainer,
    Png,
    Jpeg,

    /// <summary>No signature: the whole content must be valid UTF-8 without NUL bytes.</summary>
    Utf8Text,
}
