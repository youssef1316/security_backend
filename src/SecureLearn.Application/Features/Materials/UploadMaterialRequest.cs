namespace SecureLearn.Application.Features.Materials;

/// <summary>
/// The text fields of the multipart upload (they must come BEFORE the file part). <c>Title</c> defaults to the cleaned
/// file name; <c>VisibleFrom</c> (ISO-8601) hides the file from students until then. <c>Week</c> (1..12, form field <c>week</c>)
/// files it under a weekly segment (none = "General"); <c>Hidden</c> (form field <c>hidden</c>) keeps it from students until staff show it.
/// </summary>
public sealed record UploadMaterialRequest(string? Title, DateTimeOffset? VisibleFrom, int? Week = null, bool Hidden = false);
