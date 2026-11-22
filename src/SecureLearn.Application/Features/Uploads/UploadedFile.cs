namespace SecureLearn.Application.Features.Uploads;

/// <summary>
/// The file part of an upload, as the web layer hands it over. <see cref="FileName"/> is untrusted client text.
/// <see cref="HasMorePartsAsync"/> answers "does the request carry anything after this file?" and is asked after the
/// file was read to its end: the use case accepts exactly one file and nothing after it.
/// </summary>
public sealed record UploadedFile(string? FileName, Stream Content, Func<CancellationToken, Task<bool>> HasMorePartsAsync);
