namespace SecureLearn.Application.Features.Uploads;

/// <summary>One allowed kind of file: its extension, the content type we store and serve, and how its bytes must start.</summary>
public sealed record AllowedFileType(string Extension, string ContentType, FileSignatureKind Signature);
