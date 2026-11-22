using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SecureLearn.Application.Features.Uploads;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Content;

/// <summary>The upload gate: every rule of BACKEND_RULES section 10, through the whole pipeline with a real file store.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class MaterialUploadTests(TestDatabaseFixture database) : ContentTestBase(database)
{
    [DbFact]
    public async Task A_valid_pdf_is_stored_with_its_hash_and_detected_type()
    {
        var (ta, taId) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var bytes = PdfBytes("hello");

        using var response = await UploadAsync(ta, OfferingId, "Lecture 1.PDF", bytes, "Week 1");

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var body = await ApiClient.ReadAsync(response);
        body.GetProperty("title").GetString().ShouldBe("Week 1");
        body.GetProperty("contentType").GetString().ShouldBe("application/pdf");
        body.GetProperty("sizeBytes").GetInt64().ShouldBe(bytes.Length);
        body.GetProperty("sha256").GetString().ShouldBe(Sha256Hex(bytes));
        body.TryGetProperty("storageKey", out _).ShouldBeFalse("a storage key never reaches the client");

        var row = (await MaterialsAsync()).ShouldHaveSingleItem();
        row.OfferingId.ShouldBe(OfferingId);
        row.UploadedBy.ShouldBe(taId);
        row.Sha256.ShouldBe(Sha256Hex(bytes));
        row.StorageKey.ShouldStartWith(OfferingId.ToString("D") + "/");
        row.StorageKey.ShouldNotContain("..");
        row.StorageKey.ShouldNotContain("pdf", Case.Insensitive); // no client text and no extension in the key

        var file = StoredFiles().ShouldHaveSingleItem();
        file.Replace('\\', '/').ShouldBe(row.StorageKey);
        (await File.ReadAllBytesAsync(Path.Combine(UploadRoot, row.StorageKey))).ShouldBe(bytes);
        StagedFiles().ShouldBeEmpty();
        (await AuditRowsAsync(AuditActions.MaterialUpload)).ShouldHaveSingleItem().UserId.ShouldBe(taId);
    }

    [DbFact]
    public async Task A_utf8_text_file_is_stored_and_the_lecturer_may_upload_too()
    {
        var (lecturer, _) = await NewStaffAsync("lect.one@example.edu", RoleNames.Lecturer, OfferingId);
        var bytes = Encoding.UTF8.GetBytes("Grüße, 世界\nsecond line\n");

        using var response = await UploadAsync(lecturer, OfferingId, "notes.txt", bytes);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var body = await ApiClient.ReadAsync(response);
        body.GetProperty("contentType").GetString().ShouldBe("text/plain; charset=utf-8");
        body.GetProperty("title").GetString().ShouldBe("notes"); // no title sent: the cleaned file name without its extension
    }

    [DbFact]
    public async Task Wrong_magic_bytes_are_rejected_and_audited_and_nothing_is_stored()
    {
        var (ta, taId) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var response = await UploadAsync(ta, OfferingId, "scan.pdf", PngBytes());

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(response)).ShouldBe("upload.signature_mismatch");
        (await MaterialsAsync()).ShouldBeEmpty();
        StoredFiles().ShouldBeEmpty();
        StagedFiles().ShouldBeEmpty();

        var audit = (await AuditRowsAsync(AuditActions.UploadRejected)).ShouldHaveSingleItem();
        audit.UserId.ShouldBe(taId);
        AuditValue(audit, "reason").ShouldBe("signature_mismatch");
        AuditValue(audit, "detectedType").ShouldBe("image/png");
        AuditValue(audit, "sizeBytes").ShouldBe(PngBytes().Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        audit.NewValues!.ShouldNotContain("scan"); // the client file name is never logged
    }

    [DbFact]
    public async Task An_exe_renamed_to_pdf_fails_the_magic_check()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var response = await UploadAsync(ta, OfferingId, "setup.pdf", ExeBytes());

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(response)).ShouldBe("upload.signature_mismatch");
        var audit = (await AuditRowsAsync(AuditActions.UploadRejected)).ShouldHaveSingleItem();
        AuditValue(audit, "detectedType").ShouldBe("application/x-msdownload");
        StoredFiles().ShouldBeEmpty();
    }

    [DbFact]
    public async Task An_empty_file_is_rejected()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var response = await UploadAsync(ta, OfferingId, "empty.pdf", []);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(response)).ShouldBe("upload.empty");
        AuditValue((await AuditRowsAsync(AuditActions.UploadRejected)).ShouldHaveSingleItem(), "reason").ShouldBe("empty");
        StoredFiles().ShouldBeEmpty();
    }

    [DbFact]
    public async Task A_file_over_the_limit_answers_413_is_audited_and_leaves_nothing_behind()
    {
        var (ta, taId) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var big = PdfBytes(new string('x', (int)TestMaxBytes + 10)); // one byte over is enough, this is 10 more

        using var response = await UploadAsync(ta, OfferingId, "big.pdf", big);

        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        (await CodeOf(response)).ShouldBe("upload.too_large");
        (await MaterialsAsync()).ShouldBeEmpty();
        StoredFiles().ShouldBeEmpty();
        StagedFiles().ShouldBeEmpty();

        var audit = (await AuditRowsAsync(AuditActions.UploadRejected)).ShouldHaveSingleItem();
        audit.UserId.ShouldBe(taId);
        AuditValue(audit, "reason").ShouldBe("too_large");
        long.Parse(AuditValue(audit, "sizeBytes"), System.Globalization.CultureInfo.InvariantCulture).ShouldBeGreaterThan(TestMaxBytes);
    }

    [DbFact]
    public async Task A_file_exactly_at_the_limit_is_accepted()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var header = PdfBytes();
        var bytes = new byte[TestMaxBytes];
        header.CopyTo(bytes, 0);

        using var response = await UploadAsync(ta, OfferingId, "full.pdf", bytes);

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    [DbTheory]
    [InlineData("../../evil.pdf", "evil")]
    [InlineData("..\\..\\evil.pdf", "evil")]
    [InlineData("/etc/passwd.pdf", "passwd")]
    [InlineData("C:\\Windows\\system32\\drivers.pdf", "drivers")]
    public async Task A_path_in_the_file_name_is_cut_off_and_the_file_is_stored_safely(string clientName, string expectedTitle)
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var response = await UploadAsync(ta, OfferingId, clientName, PdfBytes());

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        (await ApiClient.ReadAsync(response)).GetProperty("title").GetString().ShouldBe(expectedTitle);
        var row = (await MaterialsAsync()).ShouldHaveSingleItem();
        row.StorageKey.ShouldNotContain("evil");
        row.StorageKey.ShouldNotContain("..");

        // The only file on disk is the GUID-named one under the root; nothing was written next to or above the root.
        StoredFiles().ShouldHaveSingleItem();
        var parent = Path.GetDirectoryName(UploadRoot)!;
        Directory.EnumerateFiles(parent, "*.pdf", SearchOption.TopDirectoryOnly).ShouldBeEmpty();
    }

    [DbTheory]
    [InlineData("invoice.exe.pdf", "upload.double_extension")]
    [InlineData("page.html.txt", "upload.double_extension")]
    [InlineData("setup.exe", "upload.extension_not_allowed")]
    [InlineData("page.html", "upload.extension_not_allowed")]
    [InlineData("image.svg", "upload.extension_not_allowed")]
    [InlineData("photo.jpeg", "upload.extension_not_allowed")]
    [InlineData("noextension", "upload.extension_not_allowed")]
    [InlineData("\u202Efdp.exe", "upload.extension_not_allowed")]
    public async Task Disallowed_or_disguised_names_are_rejected_before_any_byte_is_stored(string clientName, string expectedCode)
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var response = await UploadAsync(ta, OfferingId, clientName, PdfBytes());

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(response)).ShouldBe(expectedCode);
        (await AuditRowsAsync(AuditActions.UploadRejected)).ShouldHaveSingleItem();
        StoredFiles().ShouldBeEmpty();
        StagedFiles().ShouldBeEmpty();
    }

    [DbFact]
    public async Task A_name_with_a_dotted_base_is_fine_as_long_as_no_part_is_an_executable_extension()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var response = await UploadAsync(ta, OfferingId, "lecture.v2.final.pdf", PdfBytes());

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
    }

    [DbTheory]
    [InlineData("invalid-utf8")]
    [InlineData("nul-byte")]
    [InlineData("utf16")]
    public async Task A_txt_file_must_be_valid_utf8_without_nul(string kind)
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        byte[] bytes = kind switch
        {
            "invalid-utf8" => [0x68, 0x69, 0xFF, 0xFE, 0x20],
            "nul-byte" => [0x68, 0x00, 0x69],
            _ => [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("hello")],
        };

        using var response = await UploadAsync(ta, OfferingId, "bad.txt", bytes);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(response)).ShouldBe("upload.text_invalid");
        StoredFiles().ShouldBeEmpty();
    }

    [DbFact]
    public async Task A_multibyte_character_cut_by_the_end_of_a_txt_file_is_invalid()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        byte[] bytes = [.. "ok "u8.ToArray(), 0xE4, 0xB8]; // the first two bytes of a three-byte character

        using var response = await UploadAsync(ta, OfferingId, "cut.txt", bytes);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(response)).ShouldBe("upload.text_invalid");
    }

    [DbFact]
    public async Task A_second_file_is_refused_and_the_first_is_not_kept()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        using var content = Multipart("one.pdf", PdfBytes());
        content.Add(new ByteArrayContent(PdfBytes("two")), "file", "two.pdf");

        using var response = await ta.SendContentAsync(HttpMethod.Post, $"/api/offerings/{OfferingId}/materials", content);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(response)).ShouldBe("upload.single_file_only");
        (await MaterialsAsync()).ShouldBeEmpty();
        StoredFiles().ShouldBeEmpty();
        AuditValue((await AuditRowsAsync(AuditActions.UploadRejected)).ShouldHaveSingleItem(), "reason").ShouldBe("parts_after_file");
    }

    [DbFact]
    public async Task A_text_field_after_the_file_is_refused()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        using var content = Multipart("one.pdf", PdfBytes());
        content.Add(new StringContent("late title"), "title");

        using var response = await ta.SendContentAsync(HttpMethod.Post, $"/api/offerings/{OfferingId}/materials", content);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(response)).ShouldBe("upload.single_file_only");
        (await MaterialsAsync()).ShouldBeEmpty();
    }

    [DbFact]
    public async Task No_file_or_not_multipart_is_rejected_and_audited()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var noFile = Multipart(null, null, title: "just a title");
        using var first = await ta.SendContentAsync(HttpMethod.Post, $"/api/offerings/{OfferingId}/materials", noFile);
        using var json = await ta.PostAsync($"/api/offerings/{OfferingId}/materials", new { title = "json" });

        first.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(first)).ShouldBe("upload.file_required");
        json.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await CodeOf(json)).ShouldBe("upload.file_required");
        (await AuditRowsAsync(AuditActions.UploadRejected)).Length.ShouldBe(2);
    }

    [DbFact]
    public async Task Bad_text_fields_are_validation_errors_and_store_nothing()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var longTitle = await UploadAsync(ta, OfferingId, "a.pdf", PdfBytes(), title: new string('t', 201));
        using var badDate = await UploadAsync(ta, OfferingId, "a.pdf", PdfBytes(), visibleFrom: "next tuesday");
        using var control = await UploadAsync(ta, OfferingId, "a.pdf", PdfBytes(), title: "bad\u0001title");

        longTitle.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        badDate.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        control.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ApiClient.ReadAsync(longTitle)).GetProperty("errors").TryGetProperty("title", out _).ShouldBeTrue();
        (await ApiClient.ReadAsync(badDate)).GetProperty("errors").TryGetProperty("visibleFrom", out _).ShouldBeTrue();
        (await MaterialsAsync()).ShouldBeEmpty();
        StoredFiles().ShouldBeEmpty();
    }

    [DbFact]
    public async Task Upload_needs_the_csrf_token()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var response = await UploadAsync(ta, OfferingId, "a.pdf", PdfBytes(), withCsrf: false);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await MaterialsAsync()).ShouldBeEmpty();
        StoredFiles().ShouldBeEmpty();
    }

    [DbFact]
    public async Task Anonymous_upload_is_401()
    {
        using var anonymous = NewClient();

        using var response = await UploadAsync(anonymous, OfferingId, "a.pdf", PdfBytes(), withCsrf: false);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [DbFact]
    public async Task The_default_upload_limit_is_25_megabytes_and_the_root_is_under_data_uploads()
    {
        // A fresh app without the test overrides: the limit comes from the defaults in UploadOptions.
        await using var plain = new Infrastructure.DbAppFactory(Database);
        var options = plain.Services.GetRequiredService<IOptions<UploadOptions>>().Value;

        options.MaxBytes.ShouldBe(25L * 1024 * 1024);
        options.RootPath.ShouldBe("./data/uploads");
        options.MaxRequestBytes.ShouldBeGreaterThan(options.MaxBytes);
        new UploadOptions().MaxBytes.ShouldBe(26_214_400);
    }
}
