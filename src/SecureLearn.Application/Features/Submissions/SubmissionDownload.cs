namespace SecureLearn.Application.Features.Submissions;

/// <summary>An open stream plus the headers' values for one download. The web layer disposes the stream after sending.</summary>
public sealed record SubmissionDownload(Stream Content, string ContentType, string FileName, long Length);
