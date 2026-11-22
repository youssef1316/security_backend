using System.ComponentModel.DataAnnotations;

namespace SecureLearn.Application.Features.Uploads;

/// <summary>
/// The <c>Uploads</c> configuration section. One size setting for every upload endpoint: the default is 25 MB
/// (user decision, D72). The root is outside wwwroot and is never served by static files.
/// </summary>
public sealed class UploadOptions
{
    public const string SectionName = "Uploads";

    public const long DefaultMaxBytes = 25L * 1024 * 1024;

    /// <summary>Largest accepted file in bytes. Hard ceiling 100 MB (the Cloudflare free-plan body cap).</summary>
    [Range(1, 100L * 1024 * 1024)]
    public long MaxBytes { get; set; } = DefaultMaxBytes;

    /// <summary>Folder for stored files (relative paths resolve against the content root). Created if missing.</summary>
    [Required]
    public string RootPath { get; set; } = "./data/uploads";

    /// <summary>Room for the multipart envelope (boundaries, part headers, small text fields) on top of <see cref="MaxBytes"/>.</summary>
    public const long EnvelopeAllowanceBytes = 256 * 1024;

    /// <summary>The request body limit for an upload endpoint (the file limit plus the multipart envelope).</summary>
    public long MaxRequestBytes => MaxBytes + EnvelopeAllowanceBytes;
}
