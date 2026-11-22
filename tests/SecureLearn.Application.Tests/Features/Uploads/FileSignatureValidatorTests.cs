using System.Text;
using SecureLearn.Application.Features.Uploads;

namespace SecureLearn.Application.Tests.Features.Uploads;

public sealed class FileSignatureValidatorTests
{
    [Theory]
    [InlineData(".pdf", new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31 }, true)]
    [InlineData(".pdf", new byte[] { 0x4D, 0x5A, 0x90, 0x00 }, false)] // MZ: a Windows executable
    [InlineData(".docx", new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14 }, true)]
    [InlineData(".zip", new byte[] { 0x50, 0x4B, 0x05, 0x06 }, false)] // an empty archive
    [InlineData(".png", new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, true)]
    [InlineData(".png", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, false)]
    [InlineData(".jpg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, true)]
    [InlineData(".jpg", new byte[] { 0x89, 0x50, 0x4E, 0x47 }, false)]
    [InlineData(".pdf", new byte[] { }, false)]
    public void The_first_bytes_must_match_the_type(string extension, byte[] header, bool expected) =>
        FileSignatureValidator.Matches(AllowedFileTypes.ForExtension(extension)!, header).ShouldBe(expected);

    [Fact]
    public void Detect_names_what_the_bytes_look_like()
    {
        FileSignatureValidator.Detect("%PDF-1.7"u8).ShouldBe("application/pdf");
        FileSignatureValidator.Detect([0x4D, 0x5A, 0x00]).ShouldBe("application/x-msdownload");
        FileSignatureValidator.Detect([0x7F, 0x45, 0x4C, 0x46]).ShouldBe("application/x-elf");
        FileSignatureValidator.Detect("#!/bin/sh"u8).ShouldBe("text/x-script");
        FileSignatureValidator.Detect([1, 2, 3]).ShouldBe("unknown");
    }

    [Fact]
    public async Task Utf8_text_with_a_bom_and_multibyte_characters_is_valid_even_across_chunk_borders()
    {
        // 70,000 three-byte characters: the 64 KB read buffer cuts a character in two somewhere.
        var bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(new string('世', 70_000))).ToArray();

        (await FileSignatureValidator.IsValidUtf8TextAsync(new MemoryStream(bytes), CancellationToken.None)).ShouldBeTrue();
    }

    [Theory]
    [InlineData(new byte[] { 0x68, 0x00, 0x69 })] // NUL
    [InlineData(new byte[] { 0xC0, 0xAF })] // overlong encoding
    [InlineData(new byte[] { 0xED, 0xA0, 0x80 })] // an encoded surrogate
    [InlineData(new byte[] { 0xE4, 0xB8 })] // cut in the middle of a character
    [InlineData(new byte[] { 0xFF, 0xFE, 0x68, 0x00 })] // UTF-16 with a BOM
    public async Task Invalid_text_is_refused(byte[] bytes) =>
        (await FileSignatureValidator.IsValidUtf8TextAsync(new MemoryStream(bytes), CancellationToken.None)).ShouldBeFalse();

    [Fact]
    public void Only_the_guides_extensions_are_allowed()
    {
        AllowedFileTypes.Extensions.Order().ShouldBe([".docx", ".jpg", ".pdf", ".png", ".pptx", ".txt", ".xlsx", ".zip"]);
        AllowedFileTypes.ForExtension(".PDF").ShouldNotBeNull();
        AllowedFileTypes.ForExtension(".exe").ShouldBeNull();
        AllowedFileTypes.ForExtension(".jpeg").ShouldBeNull();
    }
}
