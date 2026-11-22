using System.Net;
using System.Text.Json;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Content;

/// <summary>
/// B1 / D98: <c>GET /api/director/offerings/{offeringId}/assignments</c>, the Course Director's minimal assignment list
/// (scope <c>ViewSubmissions</c>; no instructions, because course content is denied to the Course Director).
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class DirectorAssignmentListTests(TestDatabaseFixture database) : ContentTestBase(database)
{
    private const string SecretInstructions = "Top secret marking scheme";

    private string Url(Guid offeringId, string query = "") => $"/api/director/offerings/{offeringId}/assignments{query}";

    /// <summary>Stores an assignment straight in the database (the instructions are always filled, to prove they are never returned).</summary>
    private Task<Guid> SeedAsync(Guid offeringId, string title, DateTimeOffset dueAt, decimal maxMark = 100m, bool deleted = false) =>
        QueryAsync(async db =>
        {
            var assignment = Assignment.Create(offeringId, title, SecretInstructions, dueAt, maxMark, DirectorId);
            if (deleted)
            {
                assignment.MarkDeleted(Factory.Clock.UtcNow);
            }

            db.Assignments.Add(assignment);
            await db.SaveChangesAsync();
            return assignment.Id;
        });

    private DateTimeOffset Days(int days) => Factory.Clock.UtcNow.AddDays(days);

    [DbFact]
    public async Task The_director_gets_exactly_five_fields_and_never_the_instructions()
    {
        var id = await SeedAsync(OfferingId, "Essay 1", Days(7), 75.5m);

        using var response = await Director.GetAsync(Url(OfferingId));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var raw = await response.Content.ReadAsStringAsync();
        raw.ToLowerInvariant().ShouldNotContain("instructions");
        raw.ShouldNotContain(SecretInstructions);
        var body = JsonDocument.Parse(raw).RootElement;
        body.GetProperty("totalCount").GetInt32().ShouldBe(1);
        body.GetProperty("page").GetInt32().ShouldBe(1);
        body.GetProperty("totalPages").GetInt32().ShouldBe(1);
        var item = body.GetProperty("items").EnumerateArray().Single();
        item.EnumerateObject().Select(p => p.Name).Order().ShouldBe(["dueAt", "id", "maxMark", "offeringId", "title"]);
        item.GetProperty("id").GetGuid().ShouldBe(id);
        item.GetProperty("offeringId").GetGuid().ShouldBe(OfferingId);
        item.GetProperty("title").GetString().ShouldBe("Essay 1");
        item.GetProperty("maxMark").GetDecimal().ShouldBe(75.5m);
        item.GetProperty("dueAt").GetDateTimeOffset().ShouldBe(Days(7));
        (await AuditCountAsync(AuditActions.AccessDenied)).ShouldBe(0); // a read that is allowed leaves no denial row
    }

    [DbFact]
    public async Task The_list_is_ordered_by_due_date_then_id()
    {
        var late = await SeedAsync(OfferingId, "Late", Days(30));
        var early = await SeedAsync(OfferingId, "Early", Days(2));
        var tieA = await SeedAsync(OfferingId, "Tie A", Days(10));
        var tieB = await SeedAsync(OfferingId, "Tie B", Days(10));

        using var response = await Director.GetAsync(Url(OfferingId));

        var ids = (await BodyAsync(response)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToList();
        // PostgreSQL compares uuids byte by byte, which is the same order as their lower-case hex text.
        var ties = new[] { tieA, tieB }.OrderBy(g => g.ToString("D"), StringComparer.Ordinal);
        ids.ShouldBe([early, .. ties, late]);
    }

    [DbFact]
    public async Task Paging_works_and_a_bad_page_or_page_size_is_400()
    {
        for (var i = 1; i <= 3; i++)
        {
            await SeedAsync(OfferingId, $"A{i}", Days(i));
        }

        var second = await BodyAsync(await Director.GetAsync(Url(OfferingId, "?page=2&pageSize=2")));
        second.GetProperty("totalCount").GetInt32().ShouldBe(3);
        second.GetProperty("totalPages").GetInt32().ShouldBe(2);
        second.GetProperty("pageSize").GetInt32().ShouldBe(2);
        second.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("title").GetString()).ShouldBe(["A3"]);

        using var biggest = await Director.GetAsync(Url(OfferingId, "?pageSize=100"));
        biggest.StatusCode.ShouldBe(HttpStatusCode.OK);
        foreach (var query in new[] { "?pageSize=0", "?pageSize=101", "?page=0", "?page=-1" })
        {
            using var bad = await Director.GetAsync(Url(OfferingId, query));
            bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest, query);
        }
    }

    [DbFact]
    public async Task Deleted_assignments_and_assignments_of_other_offerings_are_not_listed()
    {
        var mine = await SeedAsync(OfferingId, "Mine", Days(5));
        await SeedAsync(OfferingId, "Deleted", Days(6), deleted: true);
        await SeedAsync(OfferingB, "Other offering", Days(7)); // same director, another offering

        var body = await BodyAsync(await Director.GetAsync(Url(OfferingId)));

        body.GetProperty("totalCount").GetInt32().ShouldBe(1);
        body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ShouldBe([mine]);
    }

    [DbFact]
    public async Task Another_director_gets_404_not_linked_and_a_denial_is_audited()
    {
        await SeedAsync(OfferingId, "Essay 1", Days(7));
        var (other, _) = await NewDirectorAsync("director.two@example.edu");
        using var otherClient = other;

        using var response = await otherClient.GetAsync(Url(OfferingId));
        using var unknown = await otherClient.GetAsync(Url(Guid.NewGuid()));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("Essay 1");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await AuditCountAsync(AuditActions.AccessDenied)).ShouldBe(2);
    }

    [DbFact]
    public async Task Student_ta_lecturer_and_the_admins_get_403_and_no_anonymous_access()
    {
        await SeedAsync(OfferingId, "Essay 1", Days(7));
        var (student, _, _) = await NewEnrolledStudentAsync("stu.one@example.edu", OfferingId);
        var (ta, _) = await NewStaffAsync("ta.one@example.edu", RoleNames.TA, OfferingId);
        var (lecturer, _) = await NewStaffAsync("lect.one@example.edu", RoleNames.Lecturer, OfferingId);
        using var studentClient = student;
        using var taClient = ta;
        using var lecturerClient = lecturer;

        foreach (var client in new[] { studentClient, taClient, lecturerClient, Sa })
        {
            using var response = await client.GetAsync(Url(OfferingId));
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        using var anonymous = NewClient();
        (await anonymous.GetAsync(Url(OfferingId))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [DbFact]
    public async Task The_normal_assignment_list_stays_403_for_the_director_and_the_ids_open_the_submissions_route()
    {
        var id = await SeedAsync(OfferingId, "Essay 1", Days(7));

        using var content = await Director.GetAsync($"/api/offerings/{OfferingId}/assignments");
        var listed = (await BodyAsync(await Director.GetAsync(Url(OfferingId)))).GetProperty("items")[0].GetProperty("id").GetGuid();
        using var submissions = await Director.GetAsync($"/api/offerings/{OfferingId}/assignments/{listed}/submissions");

        content.StatusCode.ShouldBe(HttpStatusCode.Forbidden); // separation of duties is unchanged (D98 adds a separate route)
        listed.ShouldBe(id);
        submissions.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [DbFact]
    public async Task A_director_who_must_change_the_password_first_is_gated()
    {
        await TestAccounts.CreateWithTemporaryPasswordAsync(
            Factory, "tmp.director@example.edu", Factory.Clock.UtcNow.AddHours(72), fullName: "Tmp Director", roles: RoleNames.CourseDirector);
        using var client = NewClient();
        (await client.LoginAsync("tmp.director@example.edu", TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        using var response = await client.GetAsync(Url(OfferingId));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await BodyAsync(response)).GetProperty("code").GetString().ShouldBe("password.change_required");
    }
}
