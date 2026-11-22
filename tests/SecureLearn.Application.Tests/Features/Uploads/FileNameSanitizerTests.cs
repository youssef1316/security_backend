using SecureLearn.Application.Features.Uploads;

namespace SecureLearn.Application.Tests.Features.Uploads;

public sealed class FileNameSanitizerTests
{
    [Theory]
    [InlineData("../../evil.pdf", "evil", ".pdf")]
    [InlineData("..\\..\\evil.pdf", "evil", ".pdf")]
    [InlineData("/etc/passwd.txt", "passwd", ".txt")]
    [InlineData("C:\\dir\\Report Final.DOCX", "Report Final", ".docx")]
    [InlineData("  spaced name .pdf ", "spaced name", ".pdf")]
    [InlineData("a<b>c:d\"e|f?g*h.png", "a_b_c_d_e_f_g_h", ".png")]
    [InlineData("tab\there\u0000nul\u0007bell.pdf", "tabherenulbell", ".pdf")]
    [InlineData("cv\u202Efdp.pdf", "cvfdp", ".pdf")] // right-to-left override removed
    [InlineData("name.", "name", "")]
    [InlineData("", "", "")]
    [InlineData(null, "", "")]
    [InlineData(".pdf", "", ".pdf")]
    public void Paths_and_invisible_characters_are_removed_and_the_extension_is_lower_cased(string? input, string baseName, string extension)
    {
        var result = FileNameSanitizer.Sanitize(input);

        result.BaseName.ShouldBe(baseName);
        result.Extension.ShouldBe(extension);
    }

    [Theory]
    [InlineData("invoice.exe.pdf", true)]
    [InlineData("a.HTML.txt", true)]
    [InlineData("x.js.zip", true)]
    [InlineData("lecture.v2.final.pdf", false)]
    [InlineData("exe.pdf", false)]
    [InlineData("report.pdf", false)]
    public void A_hidden_executable_extension_is_flagged(string input, bool dangerous) =>
        FileNameSanitizer.Sanitize(input).DangerousInnerExtension.ShouldBe(dangerous);

    [Fact]
    public void A_long_name_is_cut_to_255_characters_and_keeps_its_extension()
    {
        var result = FileNameSanitizer.Sanitize(new string('a', 400) + ".pdf");

        result.DisplayName.Length.ShouldBeLessThanOrEqualTo(FileNameSanitizer.MaxLength);
        result.DisplayName.ShouldEndWith(".pdf");
    }
}
