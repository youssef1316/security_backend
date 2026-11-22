using Microsoft.AspNetCore.Mvc;

namespace SecureLearn.Web.Extensions;

/// <summary>The one place that builds the safe response of a file download (materials and submissions, D76).</summary>
internal static class DownloadExtensions
{
    /// <summary>
    /// Streams the file as an attachment. Headers: <c>Content-Disposition: attachment</c> with a safe RFC 5987 name,
    /// <c>X-Content-Type-Options: nosniff</c>, <c>Content-Security-Policy: sandbox</c>, and the content type detected at upload.
    /// </summary>
    public static IActionResult Attachment(this ControllerBase controller, Stream content, string contentType, string fileName)
    {
        ArgumentNullException.ThrowIfNull(controller);
        controller.Response.Headers.ContentDisposition = ContentDispositionHeader.Attachment(fileName);
        controller.Response.Headers.XContentTypeOptions = "nosniff";
        controller.Response.Headers.ContentSecurityPolicy = "sandbox"; // the security-headers middleware keeps a policy that is already set
        return controller.File(content, contentType); // no download name here: the header above is the single source
    }
}
