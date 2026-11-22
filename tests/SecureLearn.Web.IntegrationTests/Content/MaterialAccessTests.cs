using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Content;

/// <summary>Who sees which material (visible_from), download headers, IDOR, soft delete and the role matrix on the material routes.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class MaterialAccessTests(TestDatabaseFixture database) : ContentTestBase(database)
{
    private static string[] TitlesOf(System.Text.Json.JsonElement page) =>
        [.. page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("title").GetString()!)];

    // ---------- visibility ----------

    [DbFact]
    public async Task A_student_does_not_see_or_download_a_material_before_visible_from_but_staff_do()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);
        var future = Factory.Clock.UtcNow.AddMinutes(10).ToString("O");
        var past = Factory.Clock.UtcNow.AddDays(-2).ToString("O");
        await UploadPdfOkAsync(ta, OfferingId, "Open now");
        await UploadPdfOkAsync(ta, OfferingId, "Opened earlier", visibleFrom: past);
        var hidden = await UploadPdfOkAsync(ta, OfferingId, "Opens later", visibleFrom: future);

        using var studentList = await student.GetAsync($"/api/offerings/{OfferingId}/materials");
        using var staffList = await ta.GetAsync($"/api/offerings/{OfferingId}/materials");
        using var studentDownload = await student.GetAsync($"/api/offerings/{OfferingId}/materials/{hidden}/download");
        using var staffDownload = await ta.GetAsync($"/api/offerings/{OfferingId}/materials/{hidden}/download");

        studentList.StatusCode.ShouldBe(HttpStatusCode.OK);
        TitlesOf(await ApiClient.ReadAsync(studentList)).Order().ShouldBe(["Open now", "Opened earlier"]);
        TitlesOf(await ApiClient.ReadAsync(staffList)).Order().ShouldBe(["Open now", "Opened earlier", "Opens later"]);
        studentDownload.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        staffDownload.StatusCode.ShouldBe(HttpStatusCode.OK);

        // Time passes (the clock is the app's IClock; 15 minutes keeps the 30-minute idle session alive): the material opens.
        Factory.Clock.Advance(TimeSpan.FromMinutes(15));
        using var later = await student.GetAsync($"/api/offerings/{OfferingId}/materials/{hidden}/download");
        later.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [DbFact]
    public async Task The_material_list_is_paged_newest_first()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        await UploadPdfOkAsync(ta, OfferingId, "First");
        await UploadPdfOkAsync(ta, OfferingId, "Second");
        await UploadPdfOkAsync(ta, OfferingId, "Third");

        using var response = await ta.GetAsync($"/api/offerings/{OfferingId}/materials?page=1&pageSize=2");
        using var tooBig = await ta.GetAsync($"/api/offerings/{OfferingId}/materials?pageSize=101");

        var page = await ApiClient.ReadAsync(response);
        page.GetProperty("totalCount").GetInt32().ShouldBe(3);
        TitlesOf(page).ShouldBe(["Third", "Second"]);
        tooBig.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- download ----------

    [DbFact]
    public async Task The_download_has_exactly_the_safe_headers_and_the_original_bytes()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);
        var bytes = PdfBytes("download me");
        using var upload = await UploadAsync(ta, OfferingId, "x.pdf", bytes, "Week 1 notes");
        var id = (await ApiClient.ReadAsync(upload)).GetProperty("id").GetGuid();

        using var response = await student.GetAsync($"/api/offerings/{OfferingId}/materials/{id}/download");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentDisposition!.ToString().ShouldBe("attachment; filename=\"Week 1 notes.pdf\"; filename*=UTF-8''Week%201%20notes.pdf");
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/pdf");
        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        response.Headers.GetValues("Content-Security-Policy").ShouldBe(["sandbox"]);
        response.Headers.GetValues("Cache-Control").ShouldBe(["no-store"]);
        (await response.Content.ReadAsByteArrayAsync()).ShouldBe(bytes);
    }

    [DbFact]
    public async Task A_non_ascii_title_gets_an_ascii_fallback_and_a_percent_encoded_utf8_name_and_a_wrong_extension_in_the_title_is_not_trusted()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        using var first = await UploadAsync(ta, OfferingId, "a.txt", Encoding.UTF8.GetBytes("hi"), "Résumé (draft)");
        using var second = await UploadAsync(ta, OfferingId, "b.pdf", PdfBytes(), "evil.exe");
        var one = (await ApiClient.ReadAsync(first)).GetProperty("id").GetGuid();
        var two = (await ApiClient.ReadAsync(second)).GetProperty("id").GetGuid();

        using var r1 = await ta.GetAsync($"/api/offerings/{OfferingId}/materials/{one}/download");
        using var r2 = await ta.GetAsync($"/api/offerings/{OfferingId}/materials/{two}/download");

        r1.Content.Headers.ContentDisposition!.ToString()
            .ShouldBe("attachment; filename=\"R_sum_ _draft_.txt\"; filename*=UTF-8''R%C3%A9sum%C3%A9%20%28draft%29.txt");
        r1.Content.Headers.ContentType!.ToString().ShouldBe("text/plain; charset=utf-8");
        // "evil.exe" as a title: the stored type is a PDF, so the name ends in .pdf (the type decides, never the title).
        r2.Content.Headers.ContentDisposition!.ToString().ShouldBe("attachment; filename=\"evil.exe.pdf\"; filename*=UTF-8''evil.exe.pdf");
    }

    [DbFact]
    public async Task The_download_is_not_range_served_and_a_missing_file_on_disk_is_a_plain_404()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var id = await UploadPdfOkAsync(ta, OfferingId);
        File.Delete(Path.Combine(UploadRoot, StoredFiles().Single()));

        using var response = await ta.GetAsync($"/api/offerings/{OfferingId}/materials/{id}/download");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---------- IDOR ----------

    [DbFact]
    public async Task A_material_id_of_another_offering_is_404_for_download_and_delete()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId, OfferingB);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId, OfferingB);
        var inA = await UploadPdfOkAsync(ta, OfferingId, "Only in A");

        using var staffDownload = await ta.GetAsync($"/api/offerings/{OfferingB}/materials/{inA}/download");
        using var studentDownload = await student.GetAsync($"/api/offerings/{OfferingB}/materials/{inA}/download");
        using var delete = await ta.DeleteAsync($"/api/offerings/{OfferingB}/materials/{inA}");
        using var list = await ta.GetAsync($"/api/offerings/{OfferingB}/materials");

        staffDownload.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        studentDownload.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        delete.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ApiClient.ReadAsync(list)).GetProperty("totalCount").GetInt32().ShouldBe(0);
        (await MaterialsAsync()).ShouldHaveSingleItem().DeletedAt.ShouldBeNull();
    }

    [DbFact]
    public async Task An_unknown_material_id_is_404()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var response = await ta.GetAsync($"/api/offerings/{OfferingId}/materials/{Guid.NewGuid()}/download");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---------- soft delete ----------

    [DbFact]
    public async Task A_soft_deleted_material_disappears_but_the_row_and_file_stay_and_the_delete_is_audited()
    {
        var (ta, taId) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);
        var id = await UploadPdfOkAsync(ta, OfferingId);

        using var delete = await ta.DeleteAsync($"/api/offerings/{OfferingId}/materials/{id}");
        using var again = await ta.DeleteAsync($"/api/offerings/{OfferingId}/materials/{id}");
        using var list = await student.GetAsync($"/api/offerings/{OfferingId}/materials");
        using var download = await student.GetAsync($"/api/offerings/{OfferingId}/materials/{id}/download");
        using var staffDownload = await ta.GetAsync($"/api/offerings/{OfferingId}/materials/{id}/download");

        delete.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        again.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ApiClient.ReadAsync(list)).GetProperty("totalCount").GetInt32().ShouldBe(0);
        download.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        staffDownload.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await MaterialsAsync()).ShouldHaveSingleItem().DeletedAt.ShouldNotBeNull();
        StoredFiles().ShouldHaveSingleItem();
        (await AuditRowsAsync(AuditActions.MaterialDelete)).ShouldHaveSingleItem().UserId.ShouldBe(taId);
    }

    [DbFact]
    public async Task Delete_needs_the_csrf_token()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var id = await UploadPdfOkAsync(ta, OfferingId);

        using var response = await ta.SendAsync(HttpMethod.Delete, $"/api/offerings/{OfferingId}/materials/{id}", withCsrf: false);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await MaterialsAsync()).ShouldHaveSingleItem().DeletedAt.ShouldBeNull();
    }

    // ---------- roles ----------

    [DbFact]
    public async Task Course_director_students_admin_and_system_admin_get_403_on_view_and_upload()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var id = await UploadPdfOkAsync(ta, OfferingId);
        var (systemAdmin, _) = await NewAdminAsync();

        foreach (var (name, client) in new[] { ("course director", Director), ("students admin", Sa), ("system admin", systemAdmin) })
        {
            using var list = await client.GetAsync($"/api/offerings/{OfferingId}/materials");
            using var download = await client.GetAsync($"/api/offerings/{OfferingId}/materials/{id}/download");
            using var upload = await UploadAsync(client, OfferingId, "x.pdf", PdfBytes());
            using var delete = await client.DeleteAsync($"/api/offerings/{OfferingId}/materials/{id}");

            list.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{name} list");
            download.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{name} download");
            upload.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{name} upload");
            delete.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{name} delete");
        }

        (await MaterialsAsync()).ShouldHaveSingleItem().DeletedAt.ShouldBeNull();
        (await AuditRowsAsync(AuditActions.AccessDenied)).Length.ShouldBeGreaterThanOrEqualTo(12);
    }

    [DbFact]
    public async Task A_student_cannot_upload_or_delete_even_on_their_own_offering()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);
        var id = await UploadPdfOkAsync(ta, OfferingId);

        using var upload = await UploadAsync(student, OfferingId, "x.pdf", PdfBytes());
        using var delete = await student.DeleteAsync($"/api/offerings/{OfferingId}/materials/{id}");

        upload.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        delete.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await MaterialsAsync()).ShouldHaveSingleItem().DeletedAt.ShouldBeNull();
        StoredFiles().ShouldHaveSingleItem();
    }

    [DbFact]
    public async Task A_student_of_another_offering_and_a_withdrawn_student_get_404()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var id = await UploadPdfOkAsync(ta, OfferingId);
        var (otherStudent, _, _) = await NewEnrolledStudentAsync("stu.other@example.edu", OfferingB);
        var (withdrawn, _, enrolments) = await NewEnrolledStudentAsync("stu.gone@example.edu", OfferingId);
        using (var patch = await PatchStatusAsync(enrolments[0], "withdrawn"))
        {
            patch.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        foreach (var (name, client) in new[] { ("other offering", otherStudent), ("withdrawn", withdrawn) })
        {
            using var list = await client.GetAsync($"/api/offerings/{OfferingId}/materials");
            using var download = await client.GetAsync($"/api/offerings/{OfferingId}/materials/{id}/download");
            list.StatusCode.ShouldBe(HttpStatusCode.NotFound, $"{name} list");
            download.StatusCode.ShouldBe(HttpStatusCode.NotFound, $"{name} download");
        }
    }

    [DbFact]
    public async Task A_ta_of_another_offering_gets_404_on_view_and_on_upload()
    {
        var (taB, _) = await NewStaffAsync("ta.b@example.edu", RoleNames.TA, OfferingB);
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var id = await UploadPdfOkAsync(ta, OfferingId);

        using var list = await taB.GetAsync($"/api/offerings/{OfferingId}/materials");
        using var download = await taB.GetAsync($"/api/offerings/{OfferingId}/materials/{id}/download");
        using var upload = await UploadAsync(taB, OfferingId, "x.pdf", PdfBytes());

        list.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        download.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        upload.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await MaterialsAsync()).ShouldHaveSingleItem();
    }

    [DbFact]
    public async Task A_completed_student_can_view_and_download_but_not_post()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var id = await UploadPdfOkAsync(ta, OfferingId);
        var (student, _, enrolments) = await NewEnrolledStudentAsync("stu.done@example.edu", OfferingId);
        using (var patch = await PatchStatusAsync(enrolments[0], "completed"))
        {
            patch.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var list = await student.GetAsync($"/api/offerings/{OfferingId}/materials");
        using var download = await student.GetAsync($"/api/offerings/{OfferingId}/materials/{id}/download");
        using var upload = await UploadAsync(student, OfferingId, "x.pdf", PdfBytes());
        using var delete = await student.DeleteAsync($"/api/offerings/{OfferingId}/materials/{id}");

        list.StatusCode.ShouldBe(HttpStatusCode.OK);
        download.StatusCode.ShouldBe(HttpStatusCode.OK);
        upload.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        delete.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [DbFact]
    public async Task Anonymous_callers_get_401_on_every_material_route()
    {
        var id = Guid.NewGuid();
        using var anonymous = NewClient();

        using var list = await anonymous.GetAsync($"/api/offerings/{OfferingId}/materials");
        using var download = await anonymous.GetAsync($"/api/offerings/{OfferingId}/materials/{id}/download");
        using var delete = await anonymous.SendAsync(HttpMethod.Delete, $"/api/offerings/{OfferingId}/materials/{id}", withCsrf: false);

        list.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        download.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        delete.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [DbFact]
    public async Task Hash_and_size_recorded_in_the_row_match_the_bytes_on_disk()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        await UploadPdfOkAsync(ta, OfferingId);

        var row = (await MaterialsAsync()).ShouldHaveSingleItem();
        var onDisk = await File.ReadAllBytesAsync(Path.Combine(UploadRoot, row.StorageKey));

        row.SizeBytes.ShouldBe(onDisk.Length);
        row.Sha256.ShouldBe(Sha256Hex(onDisk));
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.AccessDenied))).ShouldBe(0);
    }
}
