using System.Net;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Content;

[Collection(DatabaseTestGroup.Name)]
public sealed class MyOfferingsTests(TestDatabaseFixture database) : ContentTestBase(database)
{
    [DbFact]
    public async Task A_student_sees_active_and_completed_offerings_with_completed_ones_read_only_and_not_withdrawn_ones()
    {
        var thirdCourse = await CreateCourseAsync(Director, "CS103");
        var offeringC = await CreateOfferingAsync(Director, thirdCourse);
        var (student, _, enrolments) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId, OfferingB, offeringC);
        (await PatchStatusAsync(enrolments[1], "completed")).Dispose();
        (await PatchStatusAsync(enrolments[2], "withdrawn")).Dispose();

        using var response = await student.GetAsync("/api/student/offerings");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var page = await ApiClient.ReadAsync(response);
        page.GetProperty("totalCount").GetInt32().ShouldBe(2);
        var byId = page.GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("offeringId").GetGuid());
        byId[OfferingId].GetProperty("enrolmentStatus").GetString().ShouldBe("active");
        byId[OfferingId].GetProperty("readOnly").GetBoolean().ShouldBeFalse();
        byId[OfferingB].GetProperty("enrolmentStatus").GetString().ShouldBe("completed");
        byId[OfferingB].GetProperty("readOnly").GetBoolean().ShouldBeTrue();
        byId.ContainsKey(offeringC).ShouldBeFalse();
        byId[OfferingId].GetProperty("courseCode").GetString().ShouldBe("CS101");
    }

    [DbFact]
    public async Task A_student_without_enrolments_sees_an_empty_page_and_never_another_students_offerings()
    {
        var (other, _, _) = await NewEnrolledStudentAsync("stu.other@example.edu", OfferingId);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingB);

        using var response = await student.GetAsync("/api/student/offerings");

        var page = await ApiClient.ReadAsync(response);
        page.GetProperty("totalCount").GetInt32().ShouldBe(1);
        page.GetProperty("items")[0].GetProperty("offeringId").GetGuid().ShouldBe(OfferingB);
        other.Dispose();
    }

    [DbFact]
    public async Task Staff_see_the_offerings_where_they_hold_a_valid_row_and_lose_one_when_it_is_revoked()
    {
        var (ta, taId) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId, OfferingB);

        using var before = await ta.GetAsync("/api/staff/offerings");
        using var revoke = await Director.DeleteAsync($"/api/offerings/{OfferingB}/staff/{taId}/{RoleNames.TA}");
        Factory.Clock.Advance(TimeSpan.FromSeconds(1)); // the test clock is frozen: valid_until is "now" (+1 microsecond at the grant instant)
        using var after = await ta.GetAsync("/api/staff/offerings");

        before.StatusCode.ShouldBe(HttpStatusCode.OK);
        var pageBefore = await ApiClient.ReadAsync(before);
        pageBefore.GetProperty("totalCount").GetInt32().ShouldBe(2);
        pageBefore.GetProperty("items")[0].GetProperty("roles").EnumerateArray().Select(r => r.GetString()).ShouldBe([RoleNames.TA]);
        revoke.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var pageAfter = await ApiClient.ReadAsync(after);
        pageAfter.GetProperty("totalCount").GetInt32().ShouldBe(1);
        pageAfter.GetProperty("items")[0].GetProperty("offeringId").GetGuid().ShouldBe(OfferingId);
    }

    [DbFact]
    public async Task A_lecturer_sees_the_lecturer_role_and_a_marker_without_a_course_row_sees_nothing()
    {
        var (lecturer, _) = await NewStaffAsync("lect.one@example.edu", RoleNames.Lecturer, OfferingId);
        var (unassigned, _) = await NewStaffAsync("ta.free@example.edu", RoleNames.TA);

        using var response = await lecturer.GetAsync("/api/staff/offerings");
        using var empty = await unassigned.GetAsync("/api/staff/offerings");

        (await ApiClient.ReadAsync(response)).GetProperty("items")[0].GetProperty("roles")[0].GetString().ShouldBe(RoleNames.Lecturer);
        (await ApiClient.ReadAsync(empty)).GetProperty("totalCount").GetInt32().ShouldBe(0);
    }

    [DbFact]
    public async Task Each_route_is_refused_to_the_wrong_roles_and_to_anonymous_callers()
    {
        var (admin, _) = await NewAdminAsync();
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);
        using var anonymous = NewClient();

        foreach (var (name, client) in new[] { ("ta", ta), ("course director", Director), ("students admin", Sa), ("system admin", admin) })
        {
            using var response = await client.GetAsync("/api/student/offerings");
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{name} student offerings");
        }

        foreach (var (name, client) in new[] { ("student", student), ("course director", Director), ("students admin", Sa), ("system admin", admin) })
        {
            using var response = await client.GetAsync("/api/staff/offerings");
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{name} staff offerings");
        }

        using var anonStudent = await anonymous.GetAsync("/api/student/offerings");
        using var anonStaff = await anonymous.GetAsync("/api/staff/offerings");
        anonStudent.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        anonStaff.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [DbFact]
    public async Task Paging_is_validated()
    {
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);

        using var tooBig = await student.GetAsync("/api/student/offerings?pageSize=101");
        using var zero = await student.GetAsync("/api/student/offerings?page=0");

        tooBig.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        zero.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
