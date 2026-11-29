using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Content;

[Collection(DatabaseTestGroup.Name)]
public sealed class AssignmentTests(TestDatabaseFixture database) : ContentTestBase(database)
{
    private object Valid(string title = "Essay 1", string? dueAt = null, decimal maxMark = 100m) =>
        new { title, instructions = "Write 500 words.", dueAt = dueAt ?? Factory.Clock.UtcNow.AddDays(14).ToString("O"), maxMark };

    [DbFact]
    public async Task A_ta_creates_an_assignment_and_students_and_staff_list_it()
    {
        var (ta, taId) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);

        using var created = await ta.PostAsync($"/api/offerings/{OfferingId}/assignments", Valid());
        using var studentList = await student.GetAsync($"/api/offerings/{OfferingId}/assignments");
        using var staffList = await ta.GetAsync($"/api/offerings/{OfferingId}/assignments");

        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var body = await ApiClient.ReadAsync(created);
        body.GetProperty("title").GetString().ShouldBe("Essay 1");
        body.GetProperty("maxMark").GetDecimal().ShouldBe(100m);
        body.GetProperty("offeringId").GetGuid().ShouldBe(OfferingId);
        body.TryGetProperty("createdBy", out _).ShouldBeFalse();
        studentList.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(studentList)).GetProperty("totalCount").GetInt32().ShouldBe(1);
        (await ApiClient.ReadAsync(staffList)).GetProperty("totalCount").GetInt32().ShouldBe(1);

        var row = await QueryAsync(db => db.Assignments.AsNoTracking().SingleAsync());
        row.CreatedBy.ShouldBe(taId);
        (await AuditRowsAsync(AuditActions.AssignmentCreate)).ShouldHaveSingleItem().UserId.ShouldBe(taId);
    }

    [DbFact]
    public async Task A_lecturer_updates_an_assignment_with_old_and_new_values_audited()
    {
        var (lecturer, lecturerId) = await NewStaffAsync("lect.one@example.edu", RoleNames.Lecturer, OfferingId);
        using var created = await lecturer.PostAsync($"/api/offerings/{OfferingId}/assignments", Valid());
        var id = (await ApiClient.ReadAsync(created)).GetProperty("id").GetGuid();

        using var updated = await lecturer.SendAsync(HttpMethod.Put, $"/api/offerings/{OfferingId}/assignments/{id}", Valid("Essay 1 (revised)", maxMark: 50m));

        updated.StatusCode.ShouldBe(HttpStatusCode.OK, await updated.Content.ReadAsStringAsync());
        (await ApiClient.ReadAsync(updated)).GetProperty("title").GetString().ShouldBe("Essay 1 (revised)");
        var audit = (await AuditRowsAsync(AuditActions.AssignmentUpdate)).ShouldHaveSingleItem();
        audit.UserId.ShouldBe(lecturerId);
        JsonDocument.Parse(audit.OldValues!).RootElement.GetProperty("title").GetString().ShouldBe("Essay 1");
        JsonDocument.Parse(audit.NewValues!).RootElement.GetProperty("title").GetString().ShouldBe("Essay 1 (revised)");
    }

    [DbFact]
    public async Task An_assignment_id_of_another_offering_is_404_on_update()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId, OfferingB);
        using var created = await ta.PostAsync($"/api/offerings/{OfferingId}/assignments", Valid());
        var inA = (await ApiClient.ReadAsync(created)).GetProperty("id").GetGuid();

        using var response = await ta.SendAsync(HttpMethod.Put, $"/api/offerings/{OfferingB}/assignments/{inA}", Valid("Hijacked"));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await QueryAsync(db => db.Assignments.AsNoTracking().SingleAsync())).Title.ShouldBe("Essay 1");
        (await AuditRowsAsync(AuditActions.AssignmentUpdate)).ShouldBeEmpty();
    }

    [DbFact]
    public async Task Invalid_fields_are_400()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        var rows = new (string Title, double MaxMark, string Field)[]
        {
            ("", 100, "title"),
            ("Essay", 0, "maxMark"),
            ("Essay", -5, "maxMark"),
            ("Essay", 1000, "maxMark"),
            ("Essay", 10.123, "maxMark"),
        };
        foreach (var (title, maxMark, field) in rows)
        {
            var row = $"title=\"{title}\", maxMark={maxMark.ToString(System.Globalization.CultureInfo.InvariantCulture)}, field={field}";
            using var response = await ta.PostAsync($"/api/offerings/{OfferingId}/assignments", Valid(title, maxMark: (decimal)maxMark));

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, row);
            (await ApiClient.ReadAsync(response)).GetProperty("errors").TryGetProperty(field, out _).ShouldBeTrue(row);
            (await QueryAsync(db => db.Assignments.CountAsync())).ShouldBe(0, row);
        }
    }

    [DbFact]
    public async Task A_missing_or_absurd_due_date_is_400()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var missing = await ta.PostAsync($"/api/offerings/{OfferingId}/assignments", new { title = "No date", maxMark = 10 });
        using var absurd = await ta.PostAsync($"/api/offerings/{OfferingId}/assignments", Valid(dueAt: "0001-01-01T00:00:00Z"));

        missing.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        absurd.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ApiClient.ReadAsync(absurd)).GetProperty("errors").TryGetProperty("dueAt", out _).ShouldBeTrue();
    }

    [DbFact]
    public async Task A_due_date_with_an_offset_is_stored_as_the_same_instant()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        using var response = await ta.PostAsync($"/api/offerings/{OfferingId}/assignments", Valid(dueAt: "2030-05-01T10:00:00+02:00"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        (await QueryAsync(db => db.Assignments.AsNoTracking().SingleAsync())).DueAt
            .ShouldBe(new DateTimeOffset(2030, 5, 1, 8, 0, 0, TimeSpan.Zero));
    }

    [DbFact]
    public async Task Students_cannot_create_or_update_and_a_completed_student_can_only_read()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        using var created = await ta.PostAsync($"/api/offerings/{OfferingId}/assignments", Valid());
        var id = (await ApiClient.ReadAsync(created)).GetProperty("id").GetGuid();
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);
        var (done, _, enrolments) = await NewEnrolledStudentAsync("stu.done@example.edu", OfferingId);
        (await PatchStatusAsync(enrolments[0], "completed")).Dispose();

        foreach (var client in new[] { student, done })
        {
            using var post = await client.PostAsync($"/api/offerings/{OfferingId}/assignments", Valid("Mine"));
            using var put = await client.SendAsync(HttpMethod.Put, $"/api/offerings/{OfferingId}/assignments/{id}", Valid("Mine"));
            post.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            put.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        using var read = await done.GetAsync($"/api/offerings/{OfferingId}/assignments");
        read.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await QueryAsync(db => db.Assignments.CountAsync())).ShouldBe(1);
    }

    [DbFact]
    public async Task Other_roles_and_outsiders_are_refused_and_create_needs_csrf()
    {
        var (systemAdmin, _) = await NewAdminAsync();
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (taB, _) = await NewStaffAsync("ta.b@example.edu", RoleNames.TA, OfferingB);
        var (outsider, _, _) = await NewEnrolledStudentAsync("stu.b@example.edu", OfferingB);

        foreach (var (name, client) in new[] { ("course director", Director), ("students admin", Sa), ("system admin", systemAdmin) })
        {
            using var list = await client.GetAsync($"/api/offerings/{OfferingId}/assignments");
            using var post = await client.PostAsync($"/api/offerings/{OfferingId}/assignments", Valid());
            list.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{name} list");
            post.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{name} create");
        }

        foreach (var client in new[] { taB, outsider })
        {
            using var list = await client.GetAsync($"/api/offerings/{OfferingId}/assignments");
            list.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        using var taBPost = await taB.PostAsync($"/api/offerings/{OfferingId}/assignments", Valid());
        using var noCsrf = await ta.SendAsync(HttpMethod.Post, $"/api/offerings/{OfferingId}/assignments", Valid(), withCsrf: false);
        using var anonymous = NewClient();
        using var anon = await anonymous.GetAsync($"/api/offerings/{OfferingId}/assignments");

        taBPost.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        noCsrf.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        anon.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await QueryAsync(db => db.Assignments.CountAsync())).ShouldBe(0);
    }
}
