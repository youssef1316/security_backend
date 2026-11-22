namespace SecureLearn.Application.Features.Materials;

/// <summary>An open stream plus the headers' values for one download. The web layer disposes the stream after sending.</summary>
public sealed record MaterialDownload(Stream Content, string ContentType, string FileName, long Length);
