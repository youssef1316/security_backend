using SecureLearn.Application.Features.Uploads;

namespace SecureLearn.Web.IntegrationTests.Content;

/// <summary>The built-in upload defaults (no app and no database needed).</summary>
public sealed class UploadOptionsDefaultsTests
{
    [Fact]
    public void The_default_upload_limit_is_25_megabytes_and_the_root_is_under_data_uploads()
    {
        var options = new UploadOptions();

        options.MaxBytes.ShouldBe(25L * 1024 * 1024);
        options.RootPath.ShouldBe("./data/uploads");
        options.MaxRequestBytes.ShouldBeGreaterThan(options.MaxBytes);
        options.MaxBytes.ShouldBe(26_214_400);
    }
}
