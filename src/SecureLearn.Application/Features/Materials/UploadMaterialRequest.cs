namespace SecureLearn.Application.Features.Materials;

/// <summary>
/// The text fields of the multipart upload (they must come BEFORE the file part). <c>Title</c> defaults to the cleaned
/// file name; <c>VisibleFrom</c> (ISO-8601) hides the file from students until then.
/// </summary>
public sealed record UploadMaterialRequest(string? Title, DateTimeOffset? VisibleFrom);
