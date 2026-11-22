using SecureLearn.Application.Features.Materials;

namespace SecureLearn.Application.Tests.Features.Uploads;

public sealed class DownloadNameTests
{
    private static MaterialFile File(string title, string contentType) => new("key", title, contentType, 1);

    [Theory]
    [InlineData("Week 1", "application/pdf", "Week 1.pdf")]
    [InlineData("Week 1.pdf", "application/pdf", "Week 1.pdf")]
    [InlineData("evil.exe", "application/pdf", "evil.exe.pdf")]
    [InlineData("a/b\\c", "application/pdf", "c.pdf")]
    [InlineData("v1.2", "text/plain; charset=utf-8", "v1.2.txt")]
    [InlineData("\u0001\u202E", "image/png", "material.png")]
    public void The_extension_of_the_stored_type_always_ends_the_name(string title, string contentType, string expected) =>
        MaterialService.DownloadName(File(title, contentType)).ShouldBe(expected);
}
