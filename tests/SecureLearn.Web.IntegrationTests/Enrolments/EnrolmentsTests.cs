using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Enrolments;

/// <summary>GET/POST /api/students-admin/offerings/{offeringId}/enrolments and PATCH /api/students-admin/enrolments/{id}.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class EnrolmentsTests(TestDatabaseFixture database) : EnrolmentTestBase(database)
{
    // ---------- enrol ----------

    [DbFact]
    public async Task A_students_admin_enrols_a_student_and_it_is_audited_and_the_student_is_linked()
    {
        var studentId = await NewStudentAsync("stu@example.edu", "Stu Dent");

        using var response = await Sa.PostAsync($"/api/students-admin/offerings/{OfferingId}/enrolments", new
        {
            studentId,
            // Never taken from the body:
            status = "completed",
            enrolledBy = Guid.NewGuid(),
            offeringId = Guid.NewGuid(),
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await BodyAsync(response);
        body.GetProperty("studentId").GetGuid().ShouldBe(studentId);
        body.GetProperty("offeringId").GetGuid().ShouldBe(OfferingId);
        body.GetProperty("fullName").GetString().ShouldBe("Stu Dent");
        body.GetProperty("status").GetString().ShouldBe("active");
        body.EnumerateObject().Select(p => p.Name).Order().ShouldBe(["enrolledAt", "fullName", "id", "offeringId", "status", "studentId", "universityId"]);

        var row = await EnrolmentRowAsync(body.GetProperty("id").GetGuid());
        row.EnrolledBy.ShouldBe(SaId);
        row.Status.ShouldBe(EnrolmentStatus.Active);
        row.OfferingId.ShouldBe(OfferingId);

        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.StudentAssign));
        audit.UserId.ShouldBe(SaId);
        audit.EntityType.ShouldBe("enrolment");
        audit.EntityId.ShouldBe(row.Id.ToString());
        var values = JsonDocument.Parse(audit.NewValues!).RootElement;
        values.GetProperty("studentId").GetGuid().ShouldBe(studentId);
        values.GetProperty("offeringId").GetGuid().ShouldBe(OfferingId);

        // The student is linked with full student rights.
        (await AccessAsync(studentId, OfferingId, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.Allowed);
        (await AccessAsync(studentId, OfferingId, CourseAction.SubmitWork)).ShouldBe(CourseAccessDecision.Allowed);
    }

    [DbFact]
    public async Task A_missing_or_empty_student_id_is_400_and_nothing_is_stored()
    {
        using var none = await Sa.PostAsync($"/api/students-admin/offerings/{OfferingId}/enrolments", new { });
        using var empty = await EnrolHttpAsync(Guid.Empty);

        none.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        empty.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await BodyAsync(none)).GetProperty("errors").TryGetProperty("studentId", out _).ShouldBeTrue();
        (await EnrolmentCountAsync()).ShouldBe(0);
        (await AuditCountAsync(AuditActions.StudentAssign)).ShouldBe(0);
    }

    [DbFact]
    public async Task Someone_who_cannot_be_enrolled_is_one_and_the_same_404_so_the_route_reveals_nothing_about_accounts()
    {
        var taOnly = await NewStaffCandidateAsync("ta.only@example.edu", RoleNames.TA);
        var inactive = await NewStudentAsync("gone@example.edu", "Gone Student", active: false);
        var alsoSa = await NewStudentAsync("sa.student@example.edu", "Sa Student", true, RoleNames.StudentsAdmin);
        var alsoSysAdmin = await NewStudentAsync("root.student@example.edu", "Root Student", true, RoleNames.SystemAdmin);
        var expired = await TestAccounts.CreateAsync(Factory, "expired@example.edu", TestAccounts.StrongPassword, "Expired Student", true);
        await GrantExpiredStudentMarkerAsync(expired);

        var codes = new List<string>();
        foreach (var userId in new[] { taOnly, inactive, alsoSa, alsoSysAdmin, expired, Guid.NewGuid(), SaId })
        {
            using var response = await EnrolHttpAsync(userId);
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, userId.ToString());
            codes.Add(await CodeAsync(response));
        }

        codes.Distinct().ShouldBe(["student.target_not_found"]);
        (await EnrolmentCountAsync()).ShouldBe(0);
        (await AuditCountAsync(AuditActions.StudentAssign)).ShouldBe(0);
    }

    [DbFact]
    public async Task Enrolling_the_same_student_twice_is_409_also_after_a_withdrawal_and_the_row_stays_as_it_was()
    {
        var studentId = await NewStudentAsync("stu@example.edu");
        var enrolmentId = await EnrolOkAsync(studentId);

        using var twice = await EnrolHttpAsync(studentId);
        twice.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeAsync(twice)).ShouldBe("enrolment.exists");

        (await PatchStatusAsync(enrolmentId, "withdrawn")).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var afterWithdrawal = await EnrolHttpAsync(studentId);
        afterWithdrawal.StatusCode.ShouldBe(HttpStatusCode.Conflict);

        (await EnrolmentCountAsync()).ShouldBe(1);
        (await EnrolmentRowAsync(enrolmentId)).Status.ShouldBe(EnrolmentStatus.Withdrawn);
        (await AuditCountAsync(AuditActions.StudentAssign)).ShouldBe(1);
    }

    [DbFact]
    public async Task Two_requests_to_enrol_the_same_student_at_once_give_one_201_and_one_409()
    {
        var studentId = await NewStudentAsync("stu@example.edu");
        using var second = NewClient();
        (await second.LoginAsync(StudentsAdminEmail, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        var responses = await Task.WhenAll(EnrolHttpAsync(studentId), EnrolHttpAsync(studentId, client: second));

        responses.Select(r => r.StatusCode).Order().ShouldBe([HttpStatusCode.Created, HttpStatusCode.Conflict]);
        (await EnrolmentCountAsync()).ShouldBe(1);
        foreach (var r in responses)
        {
            r.Dispose();
        }
    }

    [DbFact]
    public async Task An_unknown_offering_is_404_for_list_and_enrol_and_an_unknown_enrolment_is_404_for_patch()
    {
        var studentId = await NewStudentAsync("stu@example.edu");
        var unknown = Guid.NewGuid();

        using var list = await Sa.GetAsync($"/api/students-admin/offerings/{unknown}/enrolments");
        using var enrol = await EnrolHttpAsync(studentId, unknown);
        using var patch = await PatchStatusAsync(unknown, "withdrawn");

        foreach (var response in new[] { list, enrol, patch })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        (await EnrolmentCountAsync()).ShouldBe(0);
    }

    [DbFact]
    public async Task An_offering_of_a_deleted_course_cannot_be_enrolled_into()
    {
        var studentId = await NewStudentAsync("stu@example.edu");
        await QueryAsync(async db =>
        {
            // Test-only write through the app account's tracked context: the soft delete of the course.
            var course = await db.Courses.SingleAsync();
            course.MarkDeleted(Factory.Clock.UtcNow);
            await db.SaveChangesAsync();
            return 0;
        });

        using var response = await EnrolHttpAsync(studentId);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [DbFact]
    public async Task Enrolling_and_changing_a_status_without_a_csrf_token_is_400_and_changes_nothing()
    {
        var studentId = await NewStudentAsync("stu@example.edu");
        var enrolled = await NewStudentAsync("other@example.edu", "Other Student");
        var enrolmentId = await EnrolOkAsync(enrolled);

        using var enrol = await Sa.PostAsync($"/api/students-admin/offerings/{OfferingId}/enrolments", new { studentId }, withCsrf: false);
        using var patch = await Sa.SendAsync(HttpMethod.Patch, $"/api/students-admin/enrolments/{enrolmentId}", new { status = "withdrawn" }, withCsrf: false);

        enrol.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        patch.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await EnrolmentCountAsync()).ShouldBe(1);
        (await EnrolmentRowAsync(enrolmentId)).Status.ShouldBe(EnrolmentStatus.Active);
    }

    // ---------- status changes (D11) ----------

    [DbTheory]
    [InlineData(EnrolmentStatus.Active, "withdrawn", HttpStatusCode.OK)]
    [InlineData(EnrolmentStatus.Active, "completed", HttpStatusCode.OK)]
    [InlineData(EnrolmentStatus.Withdrawn, "active", HttpStatusCode.OK)]
    [InlineData(EnrolmentStatus.Active, "active", HttpStatusCode.Conflict)]
    [InlineData(EnrolmentStatus.Withdrawn, "withdrawn", HttpStatusCode.Conflict)]
    [InlineData(EnrolmentStatus.Withdrawn, "completed", HttpStatusCode.Conflict)]
    [InlineData(EnrolmentStatus.Completed, "active", HttpStatusCode.Conflict)]
    [InlineData(EnrolmentStatus.Completed, "withdrawn", HttpStatusCode.Conflict)]
    [InlineData(EnrolmentStatus.Completed, "completed", HttpStatusCode.Conflict)]
    public async Task Status_moves_follow_d11_and_an_invalid_move_is_409_that_changes_and_audits_nothing(
        EnrolmentStatus from, string to, HttpStatusCode expected)
    {
        var studentId = await NewStudentAsync("stu@example.edu", "Stu Dent");
        await EnrolAsync(studentId, OfferingId, from);
        var enrolmentId = await OnlyEnrolmentIdAsync();

        using var response = await PatchStatusAsync(enrolmentId, to);

        response.StatusCode.ShouldBe(expected);
        var row = await EnrolmentRowAsync(enrolmentId);
        if (expected == HttpStatusCode.OK)
        {
            var body = await BodyAsync(response);
            body.GetProperty("status").GetString().ShouldBe(to);
            body.GetProperty("fullName").GetString().ShouldBe("Stu Dent");
            EnrolmentStatuses(row.Status).ShouldBe(to);

            var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.EnrolmentUpdate));
            audit.UserId.ShouldBe(SaId);
            audit.EntityType.ShouldBe("enrolment");
            audit.EntityId.ShouldBe(enrolmentId.ToString());
            JsonDocument.Parse(audit.NewValues!).RootElement.GetProperty("status").GetString().ShouldBe(to);
            JsonDocument.Parse(audit.OldValues!).RootElement.GetProperty("status").GetString().ShouldBe(EnrolmentStatuses(from));
        }
        else
        {
            (await CodeAsync(response)).ShouldBe("enrolment.invalid_transition");
            row.Status.ShouldBe(from);
            (await AuditCountAsync(AuditActions.EnrolmentUpdate)).ShouldBe(0);
        }
    }

    [DbFact]
    public async Task An_unknown_status_is_400_and_the_enrolment_is_untouched()
    {
        var enrolmentId = await EnrolOkAsync(await NewStudentAsync("stu@example.edu"));

        foreach (var status in new string?[] { null, "", "Active", "WITHDRAWN", "cancelled", "1", "active " })
        {
            var row = $"status={(status is null ? "null" : $"\"{status}\"")}";
            using var response = await PatchStatusAsync(enrolmentId, status);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, row);
            (await BodyAsync(response)).GetProperty("errors").TryGetProperty("status", out _).ShouldBeTrue(row);
            (await EnrolmentRowAsync(enrolmentId)).Status.ShouldBe(EnrolmentStatus.Active, row);
            (await AuditCountAsync(AuditActions.EnrolmentUpdate)).ShouldBe(0, row);
        }
    }

    [DbFact]
    public async Task A_withdrawn_student_loses_access_at_once_404_and_re_activating_brings_it_back()
    {
        var studentId = await NewStudentAsync("stu@example.edu");
        var enrolmentId = await EnrolOkAsync(studentId);
        using var student = NewClient();
        (await student.LoginAsync("stu@example.edu", TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        using (var before = await ViewContentAsync(student, OfferingId))
        {
            before.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await PatchStatusAsync(enrolmentId, "withdrawn")).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await AccessAsync(studentId, OfferingId, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.NotLinked);
        using (var after = await ViewContentAsync(student, OfferingId))
        {
            after.StatusCode.ShouldBe(HttpStatusCode.NotFound); // the same session, no new login needed
        }

        (await PatchStatusAsync(enrolmentId, "active")).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var back = await ViewContentAsync(student, OfferingId);
        back.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await AccessAsync(studentId, OfferingId, CourseAction.SubmitWork)).ShouldBe(CourseAccessDecision.Allowed);
    }

    [DbFact]
    public async Task A_completed_student_keeps_view_content_only_and_the_move_is_final()
    {
        var studentId = await NewStudentAsync("stu@example.edu");
        var enrolmentId = await EnrolOkAsync(studentId);
        using var student = NewClient();
        (await student.LoginAsync("stu@example.edu", TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        (await PatchStatusAsync(enrolmentId, "completed")).StatusCode.ShouldBe(HttpStatusCode.OK);

        using var view = await ViewContentAsync(student, OfferingId);
        view.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var upload = await student.GetAsync($"/api/_authz/offerings/{OfferingId}/upload");
        upload.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await AccessAsync(studentId, OfferingId, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.Allowed);
        foreach (var action in Enum.GetValues<CourseAction>().Where(a => a != CourseAction.ViewContent))
        {
            (await AccessAsync(studentId, OfferingId, action)).ShouldBe(CourseAccessDecision.Forbidden, action.ToString());
        }

        // Final: nothing moves a completed enrolment, and enrolling again is a duplicate.
        (await PatchStatusAsync(enrolmentId, "active")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await EnrolHttpAsync(studentId)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [DbFact]
    public async Task Re_activating_the_enrolment_of_a_deactivated_student_is_409()
    {
        var studentId = await NewStudentAsync("stu@example.edu");
        var enrolmentId = await EnrolOkAsync(studentId);
        (await PatchStatusAsync(enrolmentId, "withdrawn")).StatusCode.ShouldBe(HttpStatusCode.OK);
        await QueryAsync(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == studentId);
            user.Deactivate();
            await db.SaveChangesAsync();
            return 0;
        });

        using var response = await PatchStatusAsync(enrolmentId, "active");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeAsync(response)).ShouldBe("enrolment.student_not_eligible");
        (await EnrolmentRowAsync(enrolmentId)).Status.ShouldBe(EnrolmentStatus.Withdrawn);
    }

    // ---------- list ----------

    [DbFact]
    public async Task The_list_shows_name_university_id_and_status_never_an_email_and_can_filter_and_page()
    {
        var ann = await NewStudentAsync("ann@example.edu", "Ann Alpha");
        var bob = await NewStudentAsync("bob@example.edu", "Bob Baker");
        var cat = await NewStudentAsync("cat@example.edu", "Cat Cole");
        await EnrolOkAsync(ann);
        var bobEnrolment = await EnrolOkAsync(bob);
        await EnrolOkAsync(cat);
        (await PatchStatusAsync(bobEnrolment, "withdrawn")).EnsureSuccessStatusCode();
        var otherOffering = await CreateOfferingAsync(Director, await CreateCourseAsync(Director, "CS202"));
        await EnrolOkAsync(ann, otherOffering);

        using var all = await Sa.GetAsync($"/api/students-admin/offerings/{OfferingId}/enrolments");
        all.StatusCode.ShouldBe(HttpStatusCode.OK);
        var text = await all.Content.ReadAsStringAsync();
        text.ShouldNotContain("@");
        text.ToLowerInvariant().ShouldNotContain("email");
        var page = JsonDocument.Parse(text).RootElement;
        page.GetProperty("totalCount").GetInt32().ShouldBe(3); // the other offering's row is not here
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("fullName").GetString()).ShouldBe(["Ann Alpha", "Bob Baker", "Cat Cole"]);
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("status").GetString()).ShouldBe(["active", "withdrawn", "active"]);

        var withdrawn = await BodyAsync(await Sa.GetAsync($"/api/students-admin/offerings/{OfferingId}/enrolments?status=withdrawn"));
        withdrawn.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("studentId").GetGuid()).ShouldBe([bob]);

        var second = await BodyAsync(await Sa.GetAsync($"/api/students-admin/offerings/{OfferingId}/enrolments?page=2&pageSize=2"));
        second.GetProperty("items").GetArrayLength().ShouldBe(1);
        second.GetProperty("totalCount").GetInt32().ShouldBe(3);

        foreach (var url in new[] { "?status=bogus", "?status=Active", "?pageSize=0", "?pageSize=101", "?page=0" })
        {
            using var bad = await Sa.GetAsync($"/api/students-admin/offerings/{OfferingId}/enrolments{url}");
            bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest, url);
        }
    }

    // ---------- helpers ----------

    private static string EnrolmentStatuses(EnrolmentStatus status) =>
        SecureLearn.Application.Features.Enrolments.EnrolmentStatuses.ToText(status);

    private async Task GrantExpiredStudentMarkerAsync(Guid userId) =>
        await QueryAsync(async db =>
        {
            var roleId = await db.Roles.Where(r => r.Name == RoleNames.Student).Select(r => r.Id).SingleAsync();
            var row = UserRole.Global(userId, roleId, null, Factory.Clock.UtcNow.AddDays(-30));
            row.Revoke(Factory.Clock.UtcNow.AddDays(-1));
            db.UserRoles.Add(row);
            await db.SaveChangesAsync();
            return 0;
        });
}
