using System.Net;
using System.Text.Json;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Enrolments;

/// <summary>GET /api/students-admin/offerings and GET /api/students-admin/students.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class StudentsAdminLookupTests(TestDatabaseFixture database) : EnrolmentTestBase(database)
{
    [DbFact]
    public async Task The_offering_list_shows_code_title_year_and_term_only_newest_year_first_and_is_paged()
    {
        var courseTwo = await CreateCourseAsync(Director, "CS202");
        var later = await CreateOfferingAsync(Director, courseTwo, "2026/27", "Semester 2");

        using var response = await Sa.GetAsync("/api/students-admin/offerings");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync();
        var page = JsonDocument.Parse(text).RootElement;
        page.GetProperty("totalCount").GetInt32().ShouldBe(2);
        Item(page, 0).GetProperty("id").GetGuid().ShouldBe(later);
        Item(page, 1).GetProperty("id").GetGuid().ShouldBe(OfferingId);
        Item(page, 0).EnumerateObject().Select(p => p.Name).Order().ShouldBe(["academicYear", "courseCode", "courseTitle", "id", "term"]);
        Item(page, 0).GetProperty("courseCode").GetString().ShouldBe("CS202");
        Item(page, 1).GetProperty("academicYear").GetString().ShouldBe("2025/26");
        text.ShouldNotContain("director", Case.Insensitive);
        text.ShouldNotContain("startDate");

        var paged = await BodyAsync(await Sa.GetAsync("/api/students-admin/offerings?page=2&pageSize=1"));
        paged.GetProperty("items").GetArrayLength().ShouldBe(1);
        Item(paged, 0).GetProperty("id").GetGuid().ShouldBe(OfferingId);

        foreach (var url in new[] { "?pageSize=0", "?pageSize=101", "?page=0" })
        {
            using var bad = await Sa.GetAsync($"/api/students-admin/offerings{url}");
            bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest, url);
        }
    }

    [DbFact]
    public async Task The_student_lookup_lists_only_active_students_with_id_name_and_university_id()
    {
        var ann = await NewStudentAsync("ann@example.edu", "Ann Alpha");
        var bob = await NewStudentAsync("bob@example.edu", "Bob Baker");
        await NewStudentAsync("gone@example.edu", "Gone Student", active: false);
        await NewStaffCandidateAsync("ta@example.edu", RoleNames.TA, "Tess Assistant");
        await NewStudentAsync("sa.student@example.edu", "Sa Student", true, RoleNames.StudentsAdmin);
        await NewStudentAsync("root.student@example.edu", "Root Student", true, RoleNames.SystemAdmin);

        using var response = await Sa.GetAsync("/api/students-admin/students");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync();
        text.ShouldNotContain("@");
        text.ToLowerInvariant().ShouldNotContain("email");
        var page = JsonDocument.Parse(text).RootElement;
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ShouldBe([ann, bob]);
        Item(page, 0).EnumerateObject().Select(p => p.Name).Order().ShouldBe(["fullName", "id", "universityId"]);
    }

    [DbFact]
    public async Task The_student_lookup_searches_name_but_not_email_and_treats_wildcards_literally()
    {
        await NewStudentAsync("ann@example.edu", "Ann Alpha");
        await NewStudentAsync("hidden@example.edu", "Percent 100% Person");

        async Task<int> CountAsync(string q)
        {
            using var response = await Sa.GetAsync($"/api/students-admin/students?q={Uri.EscapeDataString(q)}");
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            return (await BodyAsync(response)).GetProperty("totalCount").GetInt32();
        }

        (await CountAsync("ann")).ShouldBe(1);
        (await CountAsync("hidden@example")).ShouldBe(0);
        (await CountAsync("100%")).ShouldBe(1);
        (await CountAsync("%")).ShouldBe(1);
        (await CountAsync("_")).ShouldBe(0);
    }

    [DbFact]
    public async Task The_student_lookup_rejects_a_bad_page_size_and_an_over_long_or_control_character_query()
    {
        foreach (var url in new[]
                 {
                     "/api/students-admin/students?pageSize=101", "/api/students-admin/students?pageSize=0", "/api/students-admin/students?page=0",
                     $"/api/students-admin/students?q={new string('a', 101)}", "/api/students-admin/students?q=%00",
                 })
        {
            using var response = await Sa.GetAsync(url);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, url);
        }
    }
}
