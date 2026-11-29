using System.Net;
using System.Text.Json;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Content;

/// <summary>Weekly segments (<c>week</c>), hiding (<c>hidden</c>) and the visibility PATCH of course materials.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class HiddenAndWeeklyMaterialTests(TestDatabaseFixture database) : ContentTestBase(database)
{
    private static JsonElement ItemByTitle(JsonElement page, string title) =>
        page.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("title").GetString() == title);

    private Task<HttpResponseMessage> SetHiddenAsync(ApiClient client, Guid offering, Guid material, bool? hidden, bool withCsrf = true) =>
        client.SendAsync(HttpMethod.Patch, $"/api/offerings/{offering}/materials/{material}/visibility", new { hidden }, withCsrf: withCsrf);

    [DbFact]
    public async Task An_upload_can_name_a_week_and_start_hidden_and_the_response_says_so()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var response = await UploadAsync(ta, OfferingId, "x.pdf", PdfBytes(), "Week 3 slides", week: "3", hidden: "true");

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var body = await ApiClient.ReadAsync(response);
        body.GetProperty("weekNumber").GetInt32().ShouldBe(3);
        body.GetProperty("isHidden").GetBoolean().ShouldBeTrue();
        var row = (await MaterialsAsync()).ShouldHaveSingleItem();
        row.WeekNumber.ShouldBe(3);
        row.IsHidden.ShouldBeTrue();
        var audit = (await AuditRowsAsync(AuditActions.MaterialUpload)).ShouldHaveSingleItem();
        AuditValue(audit, "weekNumber").ShouldBe("3");
        AuditValue(audit, "isHidden").ShouldBe("True");
    }

    [DbFact]
    public async Task Without_week_and_hidden_a_material_is_general_and_visible()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var response = await UploadAsync(ta, OfferingId, "x.pdf", PdfBytes(), "Syllabus");

        var body = await ApiClient.ReadAsync(response);
        body.GetProperty("weekNumber").ValueKind.ShouldBe(JsonValueKind.Null);
        body.GetProperty("isHidden").GetBoolean().ShouldBeFalse();
    }

    [DbFact]
    public async Task A_week_outside_1_to_12_or_not_a_whole_number_is_400_and_nothing_is_stored()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        foreach (var week in new[] { "0", "13", "-1", "two", "1.5" })
        {
            var row = $"week={week}";
            using var response = await UploadAsync(ta, OfferingId, "x.pdf", PdfBytes(), week: week);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, row);
            (await MaterialsAsync()).ShouldBeEmpty(row);
            StoredFiles().ShouldBeEmpty(row);
        }
    }

    [DbFact]
    public async Task A_hidden_value_that_is_not_true_or_false_is_400()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var response = await UploadAsync(ta, OfferingId, "x.pdf", PdfBytes(), hidden: "maybe");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await MaterialsAsync()).ShouldBeEmpty();
    }

    [DbFact]
    public async Task A_hidden_material_is_missing_for_a_student_in_the_list_and_404_on_download_but_staff_see_it()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (lecturer, _) = await NewStaffAsync("lect.one@example.edu", RoleNames.Lecturer, OfferingId);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);
        await UploadPdfOkAsync(ta, OfferingId, "Shown", week: "1");
        var secret = await UploadPdfOkAsync(ta, OfferingId, "Secret", week: "2", hidden: "true");

        var studentList = await ApiClient.ReadAsync(await student.GetAsync($"/api/offerings/{OfferingId}/materials"));
        var taList = await ApiClient.ReadAsync(await ta.GetAsync($"/api/offerings/{OfferingId}/materials"));
        var lecturerList = await ApiClient.ReadAsync(await lecturer.GetAsync($"/api/offerings/{OfferingId}/materials"));
        using var studentDownload = await student.GetAsync($"/api/offerings/{OfferingId}/materials/{secret}/download");
        using var missingDownload = await student.GetAsync($"/api/offerings/{OfferingId}/materials/{Guid.NewGuid()}/download");
        using var taDownload = await ta.GetAsync($"/api/offerings/{OfferingId}/materials/{secret}/download");

        studentList.GetProperty("totalCount").GetInt32().ShouldBe(1);
        studentList.GetProperty("items")[0].GetProperty("title").GetString().ShouldBe("Shown");
        studentList.GetProperty("items")[0].GetProperty("isHidden").GetBoolean().ShouldBeFalse();
        studentList.GetProperty("items")[0].GetProperty("weekNumber").GetInt32().ShouldBe(1);
        taList.GetProperty("totalCount").GetInt32().ShouldBe(2);
        ItemByTitle(taList, "Secret").GetProperty("isHidden").GetBoolean().ShouldBeTrue();
        ItemByTitle(taList, "Secret").GetProperty("weekNumber").GetInt32().ShouldBe(2);
        lecturerList.GetProperty("totalCount").GetInt32().ShouldBe(2);
        studentDownload.StatusCode.ShouldBe(HttpStatusCode.NotFound); // exactly like a material that does not exist
        missingDownload.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await studentDownload.Content.ReadAsStringAsync()).ShouldNotContain("hidden", Case.Insensitive);
        taDownload.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [DbFact]
    public async Task Staff_hide_and_show_a_material_and_each_change_is_audited_with_the_actor()
    {
        var (ta, taId) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (lecturer, lecturerId) = await NewStaffAsync("lect.one@example.edu", RoleNames.Lecturer, OfferingId);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);
        var material = await UploadPdfOkAsync(ta, OfferingId, "Lecture 1");

        using var hide = await SetHiddenAsync(ta, OfferingId, material, true);
        hide.StatusCode.ShouldBe(HttpStatusCode.OK, await hide.Content.ReadAsStringAsync());
        (await ApiClient.ReadAsync(hide)).GetProperty("isHidden").GetBoolean().ShouldBeTrue();
        (await ApiClient.ReadAsync(await student.GetAsync($"/api/offerings/{OfferingId}/materials"))).GetProperty("totalCount").GetInt32().ShouldBe(0);
        using var hiddenDownload = await student.GetAsync($"/api/offerings/{OfferingId}/materials/{material}/download");
        hiddenDownload.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        using var show = await SetHiddenAsync(lecturer, OfferingId, material, false);
        show.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(show)).GetProperty("isHidden").GetBoolean().ShouldBeFalse();
        (await ApiClient.ReadAsync(await student.GetAsync($"/api/offerings/{OfferingId}/materials"))).GetProperty("totalCount").GetInt32().ShouldBe(1);
        using var shownDownload = await student.GetAsync($"/api/offerings/{OfferingId}/materials/{material}/download");
        shownDownload.StatusCode.ShouldBe(HttpStatusCode.OK);

        var audit = await AuditRowsAsync(AuditActions.MaterialVisibilityChange);
        audit.Length.ShouldBe(2);
        audit[0].UserId.ShouldBe(taId);
        audit[0].EntityId.ShouldBe(material.ToString());
        AuditValue(audit[0], "isHidden").ShouldBe("True");
        JsonDocument.Parse(audit[0].OldValues!).RootElement.GetProperty("isHidden").GetBoolean().ShouldBeFalse();
        audit[1].UserId.ShouldBe(lecturerId);
        AuditValue(audit[1], "isHidden").ShouldBe("False");
    }

    [DbFact]
    public async Task Setting_the_state_a_material_already_has_changes_and_audits_nothing()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var material = await UploadPdfOkAsync(ta, OfferingId);

        using var same = await SetHiddenAsync(ta, OfferingId, material, false);

        same.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await AuditRowsAsync(AuditActions.MaterialVisibilityChange)).ShouldBeEmpty();
    }

    [DbFact]
    public async Task The_course_director_students_admin_system_admin_and_students_get_403_on_the_visibility_route_and_nothing_changes()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);
        var (systemAdmin, _) = await NewAdminAsync();
        var material = await UploadPdfOkAsync(ta, OfferingId);

        foreach (var (name, client) in new[] { ("course director", Director), ("students admin", Sa), ("system admin", systemAdmin), ("student", student) })
        {
            using var response = await SetHiddenAsync(client, OfferingId, material, true);
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, name);
        }

        using var anonymous = NewClient();
        await anonymous.FetchCsrfAsync();
        using var anon = await SetHiddenAsync(anonymous, OfferingId, material, true);
        anon.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await MaterialsAsync()).ShouldHaveSingleItem().IsHidden.ShouldBeFalse();
        (await AuditRowsAsync(AuditActions.MaterialVisibilityChange)).ShouldBeEmpty();
    }

    [DbFact]
    public async Task A_material_of_another_offering_or_an_unknown_one_is_404_and_staff_of_another_offering_are_not_linked()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId, OfferingB);
        var (taB, _) = await NewStaffAsync("ta.b@example.edu", RoleNames.TA, OfferingB);
        var inA = await UploadPdfOkAsync(ta, OfferingId);

        using var crossOffering = await SetHiddenAsync(ta, OfferingB, inA, true);
        using var unknown = await SetHiddenAsync(ta, OfferingId, Guid.NewGuid(), true);
        using var notLinked = await SetHiddenAsync(taB, OfferingId, inA, true);

        crossOffering.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        notLinked.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await MaterialsAsync()).ShouldHaveSingleItem().IsHidden.ShouldBeFalse();
    }

    [DbFact]
    public async Task The_visibility_body_needs_hidden_and_a_csrf_token()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var material = await UploadPdfOkAsync(ta, OfferingId);

        using var missing = await SetHiddenAsync(ta, OfferingId, material, null);
        using var noCsrf = await SetHiddenAsync(ta, OfferingId, material, true, withCsrf: false);

        missing.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        noCsrf.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await MaterialsAsync()).ShouldHaveSingleItem().IsHidden.ShouldBeFalse();
    }

    [DbFact]
    public async Task A_completed_student_also_never_sees_a_hidden_material()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (student, _, enrolments) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);
        var secret = await UploadPdfOkAsync(ta, OfferingId, "Secret", hidden: "true");
        using var complete = await PatchStatusAsync(enrolments[0], "completed");
        complete.StatusCode.ShouldBe(HttpStatusCode.OK);

        using var list = await student.GetAsync($"/api/offerings/{OfferingId}/materials");
        using var download = await student.GetAsync($"/api/offerings/{OfferingId}/materials/{secret}/download");

        (await ApiClient.ReadAsync(list)).GetProperty("totalCount").GetInt32().ShouldBe(0);
        download.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
