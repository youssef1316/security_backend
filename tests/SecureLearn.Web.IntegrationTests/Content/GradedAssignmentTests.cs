using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;
using SecureLearn.Web.IntegrationTests.Grading;

namespace SecureLearn.Web.IntegrationTests.Content;

/// <summary>Weekly segments, graded / ungraded assignments, the 100% weight cap and the lock after a grade is published.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class GradedAssignmentTests(TestDatabaseFixture database) : GradingTestBase(database)
{
    private object Body(string title = "Essay", bool? isGraded = null, decimal? weightPercent = null, int? weekNumber = null, decimal maxMark = 100m) =>
        new
        {
            title,
            dueAt = Factory.Clock.UtcNow.AddDays(14).ToString("O"),
            maxMark,
            isGraded,
            weightPercent,
            weekNumber,
        };

    private async Task<(HttpStatusCode Status, JsonElement Body)> CreateAsync(ApiClient staff, Guid offering, object body)
    {
        using var response = await staff.PostAsync($"/api/offerings/{offering}/assignments", body);
        return (response.StatusCode, await ApiClient.ReadAsync(response));
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> UpdateAsync(ApiClient staff, Guid offering, Guid assignment, object body)
    {
        using var response = await staff.SendAsync(HttpMethod.Put, $"/api/offerings/{offering}/assignments/{assignment}", body);
        return (response.StatusCode, await ApiClient.ReadAsync(response));
    }

    [DbFact]
    public async Task An_assignment_without_grading_fields_is_ungraded_with_no_weight_and_no_week()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        var (status, body) = await CreateAsync(ta, OfferingId, Body());

        status.ShouldBe(HttpStatusCode.Created);
        body.GetProperty("isGraded").GetBoolean().ShouldBeFalse();
        body.GetProperty("weightPercent").ValueKind.ShouldBe(JsonValueKind.Null);
        body.GetProperty("weekNumber").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [DbFact]
    public async Task A_graded_assignment_keeps_its_week_and_weight_and_students_and_staff_see_them_in_the_list()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);

        var (status, body) = await CreateAsync(ta, OfferingId, Body("Midterm", isGraded: true, weightPercent: 35.5m, weekNumber: 6));

        status.ShouldBe(HttpStatusCode.Created);
        body.GetProperty("isGraded").GetBoolean().ShouldBeTrue();
        body.GetProperty("weightPercent").GetDecimal().ShouldBe(35.5m);
        body.GetProperty("weekNumber").GetInt32().ShouldBe(6);
        foreach (var client in new[] { ta, student })
        {
            var list = await ApiClient.ReadAsync(await client.GetAsync($"/api/offerings/{OfferingId}/assignments"));
            var item = list.GetProperty("items")[0];
            item.GetProperty("isGraded").GetBoolean().ShouldBeTrue();
            item.GetProperty("weightPercent").GetDecimal().ShouldBe(35.5m);
            item.GetProperty("weekNumber").GetInt32().ShouldBe(6);
        }

        var row = await QueryAsync(db => db.Assignments.AsNoTracking().SingleAsync());
        row.IsGraded.ShouldBeTrue();
        row.WeightPercent.ShouldBe(35.5m);
    }

    [DbFact]
    public async Task The_graded_weights_of_an_offering_may_reach_exactly_100_but_never_more_422()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId, OfferingB);
        (await CreateAsync(ta, OfferingId, Body("A", isGraded: true, weightPercent: 60m))).Status.ShouldBe(HttpStatusCode.Created);

        var (tooMuch, problem) = await CreateAsync(ta, OfferingId, Body("B", isGraded: true, weightPercent: 40.01m));
        tooMuch.ShouldBe(HttpStatusCode.UnprocessableEntity);
        problem.GetProperty("code").GetString().ShouldBe("assignment.weight_exceeds_total");
        (await QueryAsync(db => db.Assignments.CountAsync())).ShouldBe(1);

        (await CreateAsync(ta, OfferingId, Body("B", isGraded: true, weightPercent: 40m))).Status.ShouldBe(HttpStatusCode.Created); // exactly 100
        (await CreateAsync(ta, OfferingId, Body("C", isGraded: true, weightPercent: 0.01m))).Status.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await CreateAsync(ta, OfferingId, Body("Quiz"))).Status.ShouldBe(HttpStatusCode.Created); // ungraded never counts
        (await CreateAsync(ta, OfferingB, Body("Other offering", isGraded: true, weightPercent: 100m))).Status.ShouldBe(HttpStatusCode.Created); // own total per offering
        (await QueryAsync(db => db.Assignments.CountAsync())).ShouldBe(4);
    }

    [DbFact]
    public async Task Updating_counts_the_other_assignments_only_so_the_same_weight_can_be_saved_again()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (_, a) = await CreateAsync(ta, OfferingId, Body("A", isGraded: true, weightPercent: 70m));
        var (_, b) = await CreateAsync(ta, OfferingId, Body("B", isGraded: true, weightPercent: 30m));
        var idA = a.GetProperty("id").GetGuid();
        var idB = b.GetProperty("id").GetGuid();

        (await UpdateAsync(ta, OfferingId, idA, Body("A renamed", isGraded: true, weightPercent: 70m))).Status.ShouldBe(HttpStatusCode.OK);
        var (over, problem) = await UpdateAsync(ta, OfferingId, idA, Body("A", isGraded: true, weightPercent: 70.5m));
        over.ShouldBe(HttpStatusCode.UnprocessableEntity);
        problem.GetProperty("code").GetString().ShouldBe("assignment.weight_exceeds_total");
        (await UpdateAsync(ta, OfferingId, idB, Body("B", isGraded: true, weightPercent: 10m))).Status.ShouldBe(HttpStatusCode.OK);
        (await UpdateAsync(ta, OfferingId, idA, Body("A", isGraded: true, weightPercent: 90m))).Status.ShouldBe(HttpStatusCode.OK);
        (await UpdateAsync(ta, OfferingId, idB, Body("B"))).Status.ShouldBe(HttpStatusCode.OK); // back to ungraded: its 10% is free again
        (await UpdateAsync(ta, OfferingId, idA, Body("A", isGraded: true, weightPercent: 100m))).Status.ShouldBe(HttpStatusCode.OK);
        (await QueryAsync(db => db.Assignments.AsNoTracking().SingleAsync(x => x.Id == idB))).WeightPercent.ShouldBeNull();
    }

    [DbFact]
    public async Task Invalid_grading_or_week_fields_are_400_and_nothing_is_stored()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);

        var rows = new (bool? IsGraded, double? Weight, int? Week)[]
        {
            (true, null, null),       // graded needs a weight
            (true, 0.0, null),
            (true, -5.0, null),
            (true, 100.01, null),
            (true, 10.555, null),
            (false, 20.0, null),      // ungraded must not carry a weight
            (null, 20.0, null),
            (false, null, 0),         // week 1..12
            (false, null, 13),
            (true, 10.0, -2),
        };
        foreach (var (isGraded, weight, week) in rows)
        {
            var row = $"isGraded={isGraded?.ToString() ?? "null"}, weight={weight?.ToString(CultureInfo.InvariantCulture) ?? "null"}, week={week?.ToString(CultureInfo.InvariantCulture) ?? "null"}";
            var (status, _) = await CreateAsync(ta, OfferingId, Body(isGraded: isGraded, weightPercent: weight is null ? null : (decimal)weight, weekNumber: week));

            status.ShouldBe(HttpStatusCode.BadRequest, row);
            (await QueryAsync(db => db.Assignments.CountAsync())).ShouldBe(0, row);
        }
    }

    [DbFact]
    public async Task Once_a_grade_is_published_graded_and_the_weight_are_locked_409_but_the_title_can_still_change()
    {
        var w = await NewGradedWorldAsync();

        var (lockedWeight, problem) = await UpdateAsync(w.Ta, OfferingId, w.Assignment, Body("Essay", isGraded: true, weightPercent: 30m));
        var (lockedOff, _) = await UpdateAsync(w.Ta, OfferingId, w.Assignment, Body("Essay"));
        var (renamed, renamedBody) = await UpdateAsync(w.Ta, OfferingId, w.Assignment, Body("Essay (renamed)", isGraded: true, weightPercent: 40m, weekNumber: 2));

        lockedWeight.ShouldBe(HttpStatusCode.Conflict);
        problem.GetProperty("code").GetString().ShouldBe("assignment.grading_locked");
        lockedOff.ShouldBe(HttpStatusCode.Conflict);
        renamed.ShouldBe(HttpStatusCode.OK);
        renamedBody.GetProperty("title").GetString().ShouldBe("Essay (renamed)");
        renamedBody.GetProperty("weightPercent").GetDecimal().ShouldBe(40m);
        var row = await QueryAsync(db => db.Assignments.AsNoTracking().SingleAsync());
        row.IsGraded.ShouldBeTrue();
        row.WeightPercent.ShouldBe(40m);
        row.WeekNumber.ShouldBe(2);
    }

    [DbFact]
    public async Task Before_any_publish_a_draft_grade_does_not_lock_the_weight()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);
        var (_, created) = await CreateAsync(ta, OfferingId, Body(isGraded: true, weightPercent: 40m));
        var id = created.GetProperty("id").GetGuid();
        var submission = await SubmitOkAsync(student, OfferingId, id);
        using var draft = await ta.SendAsync(HttpMethod.Put, $"/api/offerings/{OfferingId}/submissions/{submission}/grade", new { mark = 50m });
        draft.StatusCode.ShouldBe(HttpStatusCode.OK);

        var (status, _) = await UpdateAsync(ta, OfferingId, id, Body(isGraded: true, weightPercent: 55m));

        status.ShouldBe(HttpStatusCode.OK);
    }

    [DbFact]
    public async Task The_course_director_still_gets_403_on_the_assignment_content_routes_and_an_unlinked_ta_404()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (taB, _) = await NewStaffAsync("ta.b@example.edu", RoleNames.TA, OfferingB);

        using var director = await Director.PostAsync($"/api/offerings/{OfferingId}/assignments", Body(isGraded: true, weightPercent: 10m));
        using var unlinked = await taB.PostAsync($"/api/offerings/{OfferingId}/assignments", Body(isGraded: true, weightPercent: 10m));

        director.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        unlinked.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await QueryAsync(db => db.Assignments.CountAsync())).ShouldBe(0);
        _ = ta;
    }

    // A graded assignment (40%) with one graded and published submission.
    private async Task<(ApiClient Ta, Guid Assignment)> NewGradedWorldAsync()
    {
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (lecturer, _) = await NewStaffAsync("lect.one@example.edu", RoleNames.Lecturer, OfferingId);
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);
        var (_, created) = await CreateAsync(ta, OfferingId, Body(isGraded: true, weightPercent: 40m));
        var id = created.GetProperty("id").GetGuid();
        var submission = await SubmitOkAsync(student, OfferingId, id);
        using var draft = await ta.SendAsync(HttpMethod.Put, $"/api/offerings/{OfferingId}/submissions/{submission}/grade", new { mark = 80m });
        draft.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var publish = await lecturer.PostAsync($"/api/offerings/{OfferingId}/assignments/{id}/grades/publish");
        publish.StatusCode.ShouldBe(HttpStatusCode.OK, await publish.Content.ReadAsStringAsync());
        return (ta, id);
    }
}
