using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Grading;

/// <summary>
/// The gradebook route (<c>GET /api/offerings/{o}/gradebook</c>) against the real database: who may read it, that the Course Director
/// never gets a draft, the overall grade end to end, paging and the exact JSON the Flutter client codes against (LOCKED API CONTRACT in
/// GRADEBOOK_PLAN.md).
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class GradebookTests(TestDatabaseFixture database) : GradingTestBase(database)
{
    private string Url(Guid? offering = null, string query = "") => $"/api/offerings/{offering ?? OfferingId}/gradebook{query}";

    private DateTimeOffset Past => Factory.Clock.UtcNow.AddDays(-2);

    private DateTimeOffset Later => Factory.Clock.UtcNow.AddDays(10);

    /// <summary>A graded (weighted) or ungraded assignment made through the real API (asserts 201).</summary>
    private async Task<Guid> NewAssignmentAsync(ApiClient staff, string title, DateTimeOffset due, decimal? weight, Guid? offering = null, decimal maxMark = 100)
    {
        using var response = await staff.PostAsync($"/api/offerings/{offering ?? OfferingId}/assignments", new
        {
            title,
            dueAt = due.ToString("O"),
            maxMark,
            isGraded = weight is not null,
            weightPercent = weight,
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await ApiClient.ReadAsync(response)).GetProperty("id").GetGuid();
    }

    private async Task<(ApiClient Client, Guid Id)> NewStudentOnAsync(string email, string fullName, Guid? offering = null)
    {
        var id = await NewStudentAsync(email, fullName);
        await EnrolOkAsync(id, offering);
        var client = NewClient();
        (await client.LoginAsync(email, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        return (client, id);
    }

    private static JsonElement Row(JsonElement gradebook, Guid studentId) =>
        gradebook.GetProperty("students").GetProperty("items").EnumerateArray().Single(r => r.GetProperty("studentId").GetGuid() == studentId);

    private static JsonElement Cell(JsonElement row, int index) => row.GetProperty("cells")[index];

    // ---------- access ----------

    [DbFact]
    public async Task Ta_lecturer_and_director_of_the_offering_may_read_it()
    {
        var w = await NewWorldAsync();

        foreach (var client in new[] { w.Ta, w.Lecturer, Director })
        {
            using var response = await client.GetAsync(Url());
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        }
    }

    [DbFact]
    public async Task Student_students_admin_system_admin_and_anonymous_are_denied()
    {
        var w = await NewWorldAsync();
        var (systemAdmin, _) = await NewAdminAsync();
        using var anonymous = NewClient();
        await anonymous.FetchCsrfAsync();

        foreach (var (name, client, expected) in new[]
                 {
                     ("student", w.Student, HttpStatusCode.Forbidden),
                     ("students admin", Sa, HttpStatusCode.Forbidden),
                     ("system admin", systemAdmin, HttpStatusCode.Forbidden),
                     ("anonymous", anonymous, HttpStatusCode.Unauthorized),
                 })
        {
            using var response = await client.GetAsync(Url());
            response.StatusCode.ShouldBe(expected, name);
        }
    }

    [DbFact]
    public async Task Staff_and_director_of_another_offering_get_404_and_an_unknown_offering_is_404()
    {
        var w = await NewWorldAsync();
        var (taOfB, _) = await NewStaffAsync("ta.b@example.edu", RoleNames.TA, OfferingB);
        var (otherDirector, _) = await NewDirectorAsync("director.two@example.edu");

        // Offering A as staff of B only, or as a director who does not run A: not linked, so 404 (the same answer as "does not exist").
        foreach (var client in new[] { taOfB, otherDirector })
        {
            using var response = await client.GetAsync(Url());
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        using var unknown = await w.Ta.GetAsync(Url(Guid.NewGuid()));
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // The TA of A reading B (where they have no role): 404 as well.
        using var otherOffering = await w.Ta.GetAsync(Url(OfferingB));
        otherOffering.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [DbFact]
    public async Task Reading_the_gradebook_writes_no_audit_row()
    {
        var w = await NewWorldAsync();
        var before = await QueryAsync(db => db.AuditLogs.CountAsync());

        (await GetOkAsync(w.Ta, Url())).GetProperty("students").GetProperty("totalCount").GetInt32().ShouldBe(1);

        (await QueryAsync(db => db.AuditLogs.CountAsync())).ShouldBe(before);
    }

    // ---------- drafts ----------

    [DbFact]
    public async Task Staff_see_a_draft_and_a_provisional_overall_but_the_director_never_gets_the_draft()
    {
        var w = await NewWorldAsync();
        var essay = await NewAssignmentAsync(w.Ta, "Essay", Past, 100m);
        var submission = await SubmitOkAsync(w.Student, OfferingId, essay);
        await DraftOkAsync(w.Ta, OfferingId, submission, 73.25m);

        foreach (var staff in new[] { w.Ta, w.Lecturer })
        {
            var row = Row(await GetOkAsync(staff, Url()), w.StudentId);
            Cell(row, 0).GetProperty("state").GetString().ShouldBe("Draft"); // column 0: the essay (due in the past); NewWorldAsync's ungraded one is due later
            Cell(row, 0).GetProperty("mark").GetDecimal().ShouldBe(73.25m);
            row.GetProperty("overallPercent").GetDecimal().ShouldBe(73.25m);
            row.GetProperty("isProvisional").GetBoolean().ShouldBeTrue();
            row.GetProperty("result").GetString().ShouldBe("Pass");
        }

        using var response = await Director.GetAsync(Url());
        var text = await response.Content.ReadAsStringAsync();
        text.ShouldNotContain("73.25"); // the draft mark is nowhere in the director's response
        text.ShouldNotContain("\"Draft\"");
        var directorRow = Row(JsonDocument.Parse(text).RootElement, w.StudentId);
        Cell(directorRow, 0).GetProperty("state").GetString().ShouldBe("AwaitingGrade");
        Cell(directorRow, 0).GetProperty("mark").ValueKind.ShouldBe(JsonValueKind.Null);
        directorRow.GetProperty("overallPercent").ValueKind.ShouldBe(JsonValueKind.Null);
        directorRow.GetProperty("isProvisional").GetBoolean().ShouldBeFalse();
        directorRow.GetProperty("result").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [DbFact]
    public async Task After_publishing_everyone_including_the_director_sees_the_published_mark()
    {
        var w = await NewWorldAsync();
        var essay = await NewAssignmentAsync(w.Ta, "Essay", Past, 100m);
        var submission = await SubmitOkAsync(w.Student, OfferingId, essay);
        await DraftOkAsync(w.Ta, OfferingId, submission, 64m);
        using (var publish = await PublishAllAsync(w.Lecturer, OfferingId, essay))
        {
            publish.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        foreach (var client in new[] { w.Ta, w.Lecturer, Director })
        {
            var row = Row(await GetOkAsync(client, Url()), w.StudentId);
            Cell(row, 0).GetProperty("state").GetString().ShouldBe("Published");
            Cell(row, 0).GetProperty("mark").GetDecimal().ShouldBe(64m);
            row.GetProperty("overallPercent").GetDecimal().ShouldBe(64m);
            row.GetProperty("isProvisional").GetBoolean().ShouldBeFalse();
        }
    }

    // ---------- the overall grade end to end ----------

    [DbFact]
    public async Task Overall_counts_published_marks_and_overdue_missing_work_and_skips_not_due_awaiting_and_ungraded()
    {
        var w = await NewWorldAsync(); // its assignment is ungraded
        var essay = await NewAssignmentAsync(w.Ta, "Essay", Past, 40m);
        var project = await NewAssignmentAsync(w.Ta, "Project", Past.AddHours(1), 40m);
        var quiz = await NewAssignmentAsync(w.Ta, "Quiz", Later, 10m);     // not due, nothing handed in
        var lab = await NewAssignmentAsync(w.Ta, "Lab", Past.AddHours(2), 10m); // handed in, not marked

        var essaySubmission = await SubmitOkAsync(w.Student, OfferingId, essay);
        await DraftOkAsync(w.Ta, OfferingId, essaySubmission, 80m);
        await SubmitOkAsync(w.Student, OfferingId, lab);
        using (var publish = await PublishAllAsync(w.Lecturer, OfferingId, essay))
        {
            publish.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var gradebook = await GetOkAsync(w.Ta, Url());
        var ids = gradebook.GetProperty("assignments").EnumerateArray().Select(a => a.GetProperty("id").GetGuid()).ToList();
        var row = Row(gradebook, w.StudentId);

        string StateOf(Guid assignment) => Cell(row, ids.IndexOf(assignment)).GetProperty("state").GetString()!;
        StateOf(essay).ShouldBe("Published");
        StateOf(project).ShouldBe("Missing");
        StateOf(quiz).ShouldBe("NotDue");
        StateOf(lab).ShouldBe("AwaitingGrade");

        // counted: essay (0.8 x 40) and project (0 x 40) of weight 80 -> 32 / 80 = 40%. Default passing grade is 50, so Fail.
        row.GetProperty("overallPercent").GetDecimal().ShouldBe(40m);
        row.GetProperty("result").GetString().ShouldBe("Fail");
        gradebook.GetProperty("passingGrade").GetDecimal().ShouldBe(50m);
    }

    [DbFact]
    public async Task The_latest_attempt_is_the_one_shown()
    {
        var w = await NewWorldAsync();
        var essay = await NewAssignmentAsync(w.Ta, "Essay", Past, 100m);
        var first = await SubmitOkAsync(w.Student, OfferingId, essay, extra: "one");
        await DraftOkAsync(w.Ta, OfferingId, first, 90m);
        var second = await SubmitOkAsync(w.Student, OfferingId, essay, extra: "two"); // attempt 2, not graded yet

        var awaiting = Row(await GetOkAsync(w.Ta, Url()), w.StudentId);
        Cell(awaiting, 0).GetProperty("state").GetString().ShouldBe("AwaitingGrade");

        await DraftOkAsync(w.Ta, OfferingId, second, 35m);
        var graded = Row(await GetOkAsync(w.Ta, Url()), w.StudentId);
        Cell(graded, 0).GetProperty("mark").GetDecimal().ShouldBe(35m);
    }

    [DbFact]
    public async Task No_counted_assignment_means_no_overall_and_no_result()
    {
        var w = await NewWorldAsync(); // one ungraded assignment only

        var row = Row(await GetOkAsync(w.Ta, Url()), w.StudentId);

        row.GetProperty("overallPercent").ValueKind.ShouldBe(JsonValueKind.Null);
        row.GetProperty("result").ValueKind.ShouldBe(JsonValueKind.Null);
        row.GetProperty("isProvisional").GetBoolean().ShouldBeFalse();
    }

    [DbFact]
    public async Task The_offerings_own_passing_grade_decides_pass_or_fail()
    {
        var w = await NewWorldAsync();
        var essay = await NewAssignmentAsync(w.Ta, "Essay", Past, 100m);
        var submission = await SubmitOkAsync(w.Student, OfferingId, essay);
        await DraftOkAsync(w.Ta, OfferingId, submission, 60m);
        await QueryAsync(db => db.CourseOfferings.Where(o => o.Id == OfferingId).ExecuteUpdateAsync(s => s.SetProperty(o => o.PassingGrade, 60m)));

        var passing = Row(await GetOkAsync(w.Ta, Url()), w.StudentId);
        passing.GetProperty("result").GetString().ShouldBe("Pass"); // exactly the passing grade

        await QueryAsync(db => db.CourseOfferings.Where(o => o.Id == OfferingId).ExecuteUpdateAsync(s => s.SetProperty(o => o.PassingGrade, 60.01m)));
        Row(await GetOkAsync(w.Ta, Url()), w.StudentId).GetProperty("result").GetString().ShouldBe("Fail");
    }

    // ---------- columns and rows ----------

    [DbFact]
    public async Task Columns_are_this_offerings_assignments_by_due_date_then_title()
    {
        var w = await NewWorldAsync(); // "Essay 1", ungraded, due in 3 days
        var late = await NewAssignmentAsync(w.Ta, "Alpha", Later, 10m);
        var beta = await NewAssignmentAsync(w.Ta, "Beta", Past, 10m);
        var alpha = await NewAssignmentAsync(w.Ta, "Alpha", Past, 10m);
        var (taOfB, _) = await NewStaffAsync("ta.b@example.edu", RoleNames.TA, OfferingB);
        await NewAssignmentAsync(taOfB, "Elsewhere", Past, 10m, OfferingB); // another offering: never a column

        var gradebook = await GetOkAsync(w.Ta, Url());
        var columns = gradebook.GetProperty("assignments").EnumerateArray().ToList();

        columns.Select(c => c.GetProperty("id").GetGuid()).ShouldBe([alpha, beta, w.Assignment, late]);
        var ungraded = columns[2];
        ungraded.GetProperty("isGraded").GetBoolean().ShouldBeFalse();
        ungraded.GetProperty("weightPercent").ValueKind.ShouldBe(JsonValueKind.Null);
        // every student row has one cell per column, in the same order
        var cells = Row(gradebook, w.StudentId).GetProperty("cells").EnumerateArray().Select(c => c.GetProperty("assignmentId").GetGuid());
        cells.ShouldBe(columns.Select(c => c.GetProperty("id").GetGuid()));
    }

    [DbFact]
    public async Task Active_and_completed_students_are_listed_withdrawn_are_not_and_other_offerings_never_leak()
    {
        var w = await NewWorldAsync();
        var (_, completed) = await NewStudentOnAsync("done@example.edu", "Cleo Completed");
        var withdrawnId = await NewStudentAsync("gone@example.edu", "Wes Withdrawn");
        var withdrawnEnrolment = await EnrolOkAsync(withdrawnId);
        using (var patch = await PatchStatusAsync(withdrawnEnrolment, "withdrawn"))
        {
            patch.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (var patch = await PatchStatusAsync((await QueryAsync(db => db.Enrolments.Where(e => e.StudentId == completed).Select(e => e.Id).SingleAsync())), "completed"))
        {
            patch.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var (_, onlyInB) = await NewStudentOnAsync("b.only@example.edu", "Bea Elsewhere", OfferingB);

        var ids = (await GetOkAsync(w.Ta, Url())).GetProperty("students").GetProperty("items").EnumerateArray()
            .Select(r => r.GetProperty("studentId").GetGuid()).ToList();

        ids.ShouldContain(w.StudentId);
        ids.ShouldContain(completed);
        ids.ShouldNotContain(withdrawnId);
        ids.ShouldNotContain(onlyInB);
    }

    [DbFact]
    public async Task Students_are_sorted_by_surname_then_first_name_and_paged()
    {
        var w = await NewWorldAsync(); // "Stu Dent"
        await NewStudentOnAsync("s1@example.edu", "Zoe Adams");
        await NewStudentOnAsync("s2@example.edu", "Amy Brown");
        await NewStudentOnAsync("s3@example.edu", "Ann Adams");

        var page1 = await GetOkAsync(w.Ta, Url(query: "?page=1&pageSize=2"));
        var page2 = await GetOkAsync(w.Ta, Url(query: "?page=2&pageSize=2"));
        var page3 = await GetOkAsync(w.Ta, Url(query: "?page=3&pageSize=2"));

        string[] Names(JsonElement g) => [.. g.GetProperty("students").GetProperty("items").EnumerateArray().Select(r => r.GetProperty("displayName").GetString()!)];
        Names(page1).ShouldBe(["Ann Adams", "Zoe Adams"]);
        Names(page2).ShouldBe(["Amy Brown", "Stu Dent"]);
        Names(page3).ShouldBeEmpty();
        var students = page1.GetProperty("students");
        students.GetProperty("page").GetInt32().ShouldBe(1);
        students.GetProperty("pageSize").GetInt32().ShouldBe(2);
        students.GetProperty("totalCount").GetInt32().ShouldBe(4);
        students.GetProperty("totalPages").GetInt32().ShouldBe(2);
        // the columns come with every page
        page2.GetProperty("assignments").GetArrayLength().ShouldBe(1);
    }

    [DbFact]
    public async Task A_page_size_above_100_or_below_1_is_a_validation_error()
    {
        var w = await NewWorldAsync();

        foreach (var query in new[] { "?pageSize=101", "?pageSize=0", "?page=0" })
        {
            using var response = await w.Ta.GetAsync(Url(query: query));
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, query);
        }
    }

    // ---------- the locked JSON contract ----------

    [DbFact]
    public async Task The_json_has_exactly_the_documented_property_names_and_enum_strings()
    {
        var w = await NewWorldAsync();
        var graded = await NewAssignmentAsync(w.Ta, "Essay", Past, 60m);
        var missing = await NewAssignmentAsync(w.Ta, "Project", Past.AddHours(1), 40m);
        var upcoming = await NewAssignmentAsync(w.Ta, "Quiz", Later, null);
        var submission = await SubmitOkAsync(w.Student, OfferingId, graded);
        await DraftOkAsync(w.Ta, OfferingId, submission, 55.5m);
        var (second, secondId) = await NewStudentOnAsync("second@example.edu", "Sam Second");
        var secondSubmission = await SubmitOkAsync(second, OfferingId, graded, extra: "x");
        await DraftOkAsync(w.Ta, OfferingId, secondSubmission, 10m);
        using (var publish = await PublishAllAsync(w.Lecturer, OfferingId, graded))
        {
            publish.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var gradebook = await GetOkAsync(w.Lecturer, Url());

        static string[] Names(JsonElement element) => [.. element.EnumerateObject().Select(p => p.Name)];
        Names(gradebook).ShouldBe(["offeringId", "passingGrade", "assignments", "students"]);
        gradebook.GetProperty("offeringId").GetGuid().ShouldBe(OfferingId);
        gradebook.GetProperty("passingGrade").ValueKind.ShouldBe(JsonValueKind.Number);
        Names(gradebook.GetProperty("assignments")[0]).ShouldBe(["id", "title", "maxMark", "isGraded", "weightPercent", "dueAt"]);
        gradebook.GetProperty("assignments")[0].GetProperty("dueAt").GetDateTimeOffset().ShouldNotBe(default);
        Names(gradebook.GetProperty("students")).ShouldBe(["items", "page", "pageSize", "totalCount", "totalPages"]);

        var row = Row(gradebook, w.StudentId);
        Names(row).ShouldBe(["studentId", "displayName", "cells", "overallPercent", "isProvisional", "result"]);
        Names(Cell(row, 0)).ShouldBe(["assignmentId", "state", "mark"]);

        var ids = gradebook.GetProperty("assignments").EnumerateArray().Select(a => a.GetProperty("id").GetGuid()).ToList();
        string State(JsonElement r, Guid assignment) => Cell(r, ids.IndexOf(assignment)).GetProperty("state").GetString()!;
        State(row, graded).ShouldBe("Published");
        State(row, missing).ShouldBe("Missing");
        State(row, upcoming).ShouldBe("NotDue");
        row.GetProperty("result").GetString().ShouldBeOneOf("Pass", "Fail");

        // AwaitingGrade is the fifth state: a newer attempt that no one has graded yet.
        await SubmitOkAsync(second, OfferingId, graded, extra: "again");
        State(Row(await GetOkAsync(w.Lecturer, Url()), secondId), graded).ShouldBe("AwaitingGrade");
    }

    [DbFact]
    public async Task The_draft_state_is_serialized_as_Draft_for_staff()
    {
        var w = await NewWorldAsync();
        var essay = await NewAssignmentAsync(w.Ta, "Essay", Past, 100m);
        await DraftOkAsync(w.Ta, OfferingId, await SubmitOkAsync(w.Student, OfferingId, essay), 50m);

        var text = await (await w.Ta.GetAsync(Url())).Content.ReadAsStringAsync();

        text.ShouldContain("\"state\":\"Draft\"");
        text.ShouldContain("\"isProvisional\":true");
    }
}
