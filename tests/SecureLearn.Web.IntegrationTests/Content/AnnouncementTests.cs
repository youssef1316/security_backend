using System.Net;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Content;

[Collection(DatabaseTestGroup.Name)]
public sealed class AnnouncementTests(TestDatabaseFixture database) : ContentTestBase(database)
{
    private static readonly object Notice = new { title = "Room change", body = "Lecture moves to room 4.\nSee you there." };

    [DbFact]
    public async Task A_ta_posts_an_offering_announcement_and_students_read_it_newest_first()
    {
        var (ta, taId) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);

        using var first = await ta.PostAsync($"/api/offerings/{OfferingId}/announcements", Notice);
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        using var second = await ta.PostAsync($"/api/offerings/{OfferingId}/announcements", new { title = "Exam date", body = "Friday." });
        using var list = await student.GetAsync($"/api/offerings/{OfferingId}/announcements");

        first.StatusCode.ShouldBe(HttpStatusCode.Created, await first.Content.ReadAsStringAsync());
        second.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = await ApiClient.ReadAsync(first);
        created.GetProperty("offeringId").GetGuid().ShouldBe(OfferingId);
        created.GetProperty("authorName").GetString().ShouldNotBeNullOrEmpty();
        list.StatusCode.ShouldBe(HttpStatusCode.OK);
        var page = await ApiClient.ReadAsync(list);
        page.GetProperty("totalCount").GetInt32().ShouldBe(2);
        page.GetProperty("items")[0].GetProperty("title").GetString().ShouldBe("Exam date");
        (await AuditRowsAsync(AuditActions.AnnouncementCreate)).Length.ShouldBe(2);
        (await QueryAsync(db => db.Announcements.AsNoTracking().FirstAsync())).AuthorId.ShouldBe(taId);
    }

    [DbFact]
    public async Task Soft_delete_hides_the_announcement_and_is_audited()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        using var created = await ta.PostAsync($"/api/offerings/{OfferingId}/announcements", Notice);
        var id = (await ApiClient.ReadAsync(created)).GetProperty("id").GetGuid();

        using var delete = await ta.DeleteAsync($"/api/offerings/{OfferingId}/announcements/{id}");
        using var again = await ta.DeleteAsync($"/api/offerings/{OfferingId}/announcements/{id}");
        using var list = await ta.GetAsync($"/api/offerings/{OfferingId}/announcements");

        delete.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        again.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await ApiClient.ReadAsync(list)).GetProperty("totalCount").GetInt32().ShouldBe(0);
        (await QueryAsync(db => db.Announcements.IgnoreQueryFilters().AsNoTracking().SingleAsync())).DeletedAt.ShouldNotBeNull();
        (await AuditRowsAsync(AuditActions.AnnouncementDelete)).ShouldHaveSingleItem();
    }

    [DbFact]
    public async Task An_announcement_of_another_scope_is_404_on_delete()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId, OfferingB);
        var (admin, _) = await NewAdminAsync();
        using var inA = await ta.PostAsync($"/api/offerings/{OfferingId}/announcements", Notice);
        using var global = await admin.PostAsync("/api/announcements/global", Notice);
        var inAId = (await ApiClient.ReadAsync(inA)).GetProperty("id").GetGuid();
        var globalId = (await ApiClient.ReadAsync(global)).GetProperty("id").GetGuid();

        using var wrongOffering = await ta.DeleteAsync($"/api/offerings/{OfferingB}/announcements/{inAId}");
        using var globalViaOffering = await ta.DeleteAsync($"/api/offerings/{OfferingId}/announcements/{globalId}");
        using var offeringViaGlobal = await admin.DeleteAsync($"/api/announcements/global/{inAId}");

        wrongOffering.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        globalViaOffering.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        offeringViaGlobal.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await QueryAsync(db => db.Announcements.CountAsync())).ShouldBe(2);
    }

    [DbFact]
    public async Task Students_cannot_post_and_a_completed_student_can_only_read()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        using var created = await ta.PostAsync($"/api/offerings/{OfferingId}/announcements", Notice);
        var id = (await ApiClient.ReadAsync(created)).GetProperty("id").GetGuid();
        var (done, _, enrolments) = await NewEnrolledStudentAsync("stu.done@example.edu", OfferingId);
        (await PatchStatusAsync(enrolments[0], "completed")).Dispose();

        using var list = await done.GetAsync($"/api/offerings/{OfferingId}/announcements");
        using var post = await done.PostAsync($"/api/offerings/{OfferingId}/announcements", Notice);
        using var delete = await done.DeleteAsync($"/api/offerings/{OfferingId}/announcements/{id}");

        list.StatusCode.ShouldBe(HttpStatusCode.OK);
        post.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        delete.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [DbFact]
    public async Task Roles_outside_the_offering_are_refused()
    {
        var (admin, _) = await NewAdminAsync();
        var (taB, _) = await NewStaffAsync("ta.b@example.edu", RoleNames.TA, OfferingB);
        var (outsider, _, _) = await NewEnrolledStudentAsync("stu.b@example.edu", OfferingB);

        foreach (var (name, client) in new[] { ("course director", Director), ("students admin", Sa), ("system admin", admin) })
        {
            using var list = await client.GetAsync($"/api/offerings/{OfferingId}/announcements");
            using var post = await client.PostAsync($"/api/offerings/{OfferingId}/announcements", Notice);
            list.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{name} list");
            post.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{name} post");
        }

        foreach (var client in new[] { taB, outsider })
        {
            using var list = await client.GetAsync($"/api/offerings/{OfferingId}/announcements");
            list.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        using var taBPost = await taB.PostAsync($"/api/offerings/{OfferingId}/announcements", Notice);
        taBPost.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await QueryAsync(db => db.Announcements.CountAsync())).ShouldBe(0);
    }

    [DbFact]
    public async Task Missing_text_is_400()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        foreach (var (title, body, field) in new[] { ("", "body", "title"), ("title", "", "body") })
        {
            var row = $"title=\"{title}\", body=\"{body}\", field={field}";
            using var response = await ta.PostAsync($"/api/offerings/{OfferingId}/announcements", new { title, body });

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, row);
            (await ApiClient.ReadAsync(response)).GetProperty("errors").TryGetProperty(field, out _).ShouldBeTrue(row);
        }
    }

    [DbFact]
    public async Task Posting_needs_the_csrf_token()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var response = await ta.SendAsync(HttpMethod.Post, $"/api/offerings/{OfferingId}/announcements", Notice, withCsrf: false);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- global ----------

    [DbFact]
    public async Task Only_a_system_admin_posts_global_announcements_and_every_signed_in_user_reads_them()
    {
        var (admin, adminId) = await NewAdminAsync();
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);

        using var posted = await admin.PostAsync("/api/announcements/global", Notice);
        posted.StatusCode.ShouldBe(HttpStatusCode.Created, await posted.Content.ReadAsStringAsync());
        (await ApiClient.ReadAsync(posted)).GetProperty("offeringId").ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Null);

        foreach (var (name, client) in new[] { ("ta", ta), ("student", student), ("course director", Director), ("students admin", Sa) })
        {
            using var post = await client.PostAsync("/api/announcements/global", Notice);
            using var read = await client.GetAsync("/api/announcements/global");
            post.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{name} post");
            read.StatusCode.ShouldBe(HttpStatusCode.OK, $"{name} read");
            (await ApiClient.ReadAsync(read)).GetProperty("totalCount").GetInt32().ShouldBe(1);
        }

        using var adminRead = await admin.GetAsync("/api/announcements/global");
        adminRead.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await AuditRowsAsync(AuditActions.AnnouncementCreate)).ShouldHaveSingleItem().UserId.ShouldBe(adminId);
        (await QueryAsync(db => db.Announcements.AsNoTracking().SingleAsync())).OfferingId.ShouldBeNull();
    }

    [DbFact]
    public async Task Global_announcements_are_not_mixed_into_offering_lists_and_can_be_deleted_by_the_system_admin()
    {
        var (admin, _) = await NewAdminAsync();
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        using var global = await admin.PostAsync("/api/announcements/global", Notice);
        var id = (await ApiClient.ReadAsync(global)).GetProperty("id").GetGuid();

        using var offeringList = await ta.GetAsync($"/api/offerings/{OfferingId}/announcements");
        using var taDelete = await ta.DeleteAsync($"/api/announcements/global/{id}");
        using var delete = await admin.DeleteAsync($"/api/announcements/global/{id}");
        using var after = await admin.GetAsync("/api/announcements/global");

        (await ApiClient.ReadAsync(offeringList)).GetProperty("totalCount").GetInt32().ShouldBe(0);
        taDelete.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        delete.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await ApiClient.ReadAsync(after)).GetProperty("totalCount").GetInt32().ShouldBe(0);
    }

    [DbFact]
    public async Task Global_announcements_need_a_session_and_global_posting_needs_csrf()
    {
        var (admin, _) = await NewAdminAsync();
        using var anonymous = NewClient();

        using var anon = await anonymous.GetAsync("/api/announcements/global");
        using var noCsrf = await admin.SendAsync(HttpMethod.Post, "/api/announcements/global", Notice, withCsrf: false);

        anon.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        noCsrf.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
