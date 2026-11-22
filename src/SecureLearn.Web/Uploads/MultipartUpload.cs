using SecureLearn.Application.Features.Uploads;

namespace SecureLearn.Web.Uploads;

/// <summary>What <see cref="MultipartUploadReader"/> found: the text fields that came before the file, and the file (null when there is none).</summary>
internal sealed record MultipartUpload(IReadOnlyDictionary<string, string> Fields, UploadedFile? File);
