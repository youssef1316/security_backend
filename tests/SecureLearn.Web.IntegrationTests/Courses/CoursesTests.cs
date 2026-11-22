using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Courses;

/// <summary>POST /api/courses, POST /api/courses/{id}/offerings and GET /api/director/offerings.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class CoursesTests(TestDatabaseFixture database) : CourseTestBase(database)
{
    // ---------- create course ----------

    [DbFact]
    public async Task A_course_director_creates_a_course_owned_by_them_and_it_is_audited()
    {
        var (client, directorId) = await NewDirectorAsync();
        using var _ = client;

        using var response = await client.PostAsync("/api/courses", new
        {
            code = "cs101",
            title = "  Introduction to Computing ",
            credits = 15,
            description = "Basics.",
            departmentId = DepartmentId,
            createdBy = Guid.NewGuid(), // never taken from the body
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await BodyAsync(response);
        body.GetProperty("code").GetString().ShouldBe("CS101"); // stored upper-case
        body.GetProperty("title").GetString().ShouldBe("Introduction to Computing");
        body.GetProperty("credits").GetInt32().ShouldBe(15);

        var course = await QueryAsync(db => db.Courses.AsNoTracking().SingleAsync());
        course.CreatedBy.ShouldBe(directorId);
        course.DepartmentId.ShouldBe(DepartmentId);

        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.CourseCreate));
        audit.UserId.ShouldBe(directorId);
        audit.EntityId.ShouldBe(course.Id.ToString());
        JsonDocument.Parse(audit.NewValues!).RootElement.GetProperty("code").GetString().ShouldBe("CS101");
    }

    [DbFact]
    public async Task A_course_can_name_a_programme_of_its_own_department()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;
        var programmeId = await SeedProgrammeAsync(DepartmentId, "BSC-CS");

        using var response = await client.PostAsync("/api/courses", new
        {
            code = "CS101",
            title = "Intro",
            credits = 10,
            departmentId = DepartmentId,
            programmeId,
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await QueryAsync(db => db.Courses.AsNoTracking().SingleAsync())).ProgrammeId.ShouldBe(programmeId);
    }

    [DbFact]
    public async Task Unknown_department_unknown_programme_or_a_programme_of_another_department_is_400_and_nothing_is_stored()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;
        var otherDepartment = await SeedDepartmentAsync("EE");
        var foreignProgramme = await SeedProgrammeAsync(otherDepartment, "BENG-EE");

        var bodies = new object[]
        {
            new { code = "CS101", title = "Intro", credits = 10, departmentId = Guid.NewGuid() },
            new { code = "CS101", title = "Intro", credits = 10, departmentId = DepartmentId, programmeId = Guid.NewGuid() },
            new { code = "CS101", title = "Intro", credits = 10, departmentId = DepartmentId, programmeId = foreignProgramme },
        };
        foreach (var body in bodies)
        {
            using var response = await client.PostAsync("/api/courses", body);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, JsonSerializer.Serialize(body));
        }

        (await QueryAsync(db => db.Courses.CountAsync())).ShouldBe(0);
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.CourseCreate))).ShouldBe(0);
    }

    [DbTheory]
    [InlineData(null, "Intro", 10)]
    [InlineData("", "Intro", 10)]
    [InlineData("CS 101", "Intro", 10)]
    [InlineData("CS/101", "Intro", 10)]
    [InlineData("THIS-CODE-IS-WAY-TOO-LONG", "Intro", 10)]
    [InlineData("CS101", null, 10)]
    [InlineData("CS101", "   ", 10)]
    [InlineData("CS101", "Bad\u0007Title", 10)]
    [InlineData("CS101", "Intro", 0)]
    [InlineData("CS101", "Intro", 121)]
    [InlineData("CS101", "Intro", null)]
    public async Task Invalid_course_fields_are_400(string? code, string? title, int? credits)
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;

        using var response = await client.PostAsync("/api/courses", new { code, title, credits, departmentId = DepartmentId });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await QueryAsync(db => db.Courses.CountAsync())).ShouldBe(0);
    }

    [DbFact]
    public async Task A_missing_department_a_too_long_title_and_a_too_long_description_are_400()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;

        foreach (var body in new object[]
                 {
                     new { code = "CS101", title = "Intro", credits = 10 },
                     new { code = "CS101", title = new string('t', 201), credits = 10, departmentId = DepartmentId },
                     new { code = "CS101", title = "Intro", credits = 10, description = new string('d', 4001), departmentId = DepartmentId },
                     new { code = "CS101", title = "Intro", credits = 10, departmentId = Guid.Empty },
                 })
        {
            using var response = await client.PostAsync("/api/courses", body);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, JsonSerializer.Serialize(body));
        }
    }

    [DbFact]
    public async Task A_duplicate_course_code_is_409_whatever_the_letter_case()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;
        await CreateCourseAsync(client, "CS101");

        using var same = await client.PostAsync("/api/courses", new { code = "CS101", title = "Again", credits = 10, departmentId = DepartmentId });
        using var lower = await client.PostAsync("/api/courses", new { code = "cs101", title = "Again", credits = 10, departmentId = DepartmentId });

        same.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        lower.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await BodyAsync(same)).GetProperty("code").GetString().ShouldBe("course.code_taken");
        (await QueryAsync(db => db.Courses.CountAsync())).ShouldBe(1);
    }

    [DbFact]
    public async Task A_soft_deleted_course_keeps_its_code_reserved()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;
        var courseId = await CreateCourseAsync(client, "CS101");
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Courses.SingleAsync(x => x.Id == courseId)).MarkDeleted(Factory.Clock.UtcNow);
            await db.SaveChangesAsync();
        }

        using var response = await client.PostAsync("/api/courses", new { code = "CS101", title = "Again", credits = 10, departmentId = DepartmentId });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [DbFact]
    public async Task Two_requests_for_the_same_new_code_at_the_same_time_give_one_201_and_one_409()
    {
        var (first, _) = await NewDirectorAsync();
        using var firstClient = first;
        // A second browser (own cookie jar: the test client's jar is not safe for two requests at once).
        using var secondClient = NewClient();
        (await secondClient.LoginAsync(DirectorEmail, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        var responses = await Task.WhenAll(
            firstClient.PostAsync("/api/courses", new { code = "RACE1", title = "Race", credits = 10, departmentId = DepartmentId }),
            secondClient.PostAsync("/api/courses", new { code = "RACE1", title = "Race", credits = 10, departmentId = DepartmentId }));

        responses.Select(r => r.StatusCode).Order().ShouldBe([HttpStatusCode.Created, HttpStatusCode.Conflict]);
        (await QueryAsync(db => db.Courses.CountAsync())).ShouldBe(1);
        foreach (var r in responses)
        {
            r.Dispose();
        }
    }

    [DbFact]
    public async Task The_unique_index_is_the_final_word_the_unit_of_work_reports_a_concurrent_duplicate_as_false()
    {
        var (_, directorId) = await NewDirectorAsync();

        await using var first = Factory.Services.CreateAsyncScope();
        await using var second = Factory.Services.CreateAsyncScope();
        first.ServiceProvider.GetRequiredService<ICourseDirectorGateway>()
            .AddCourse(Course.Create(DepartmentId, null, "DUP1", "First", 10, null, directorId));
        second.ServiceProvider.GetRequiredService<ICourseDirectorGateway>()
            .AddCourse(Course.Create(DepartmentId, null, "DUP1", "Second", 10, null, directorId));

        (await first.ServiceProvider.GetRequiredService<IUnitOfWork>().TrySaveChangesAsync(CancellationToken.None)).ShouldBeTrue();
        (await second.ServiceProvider.GetRequiredService<IUnitOfWork>().TrySaveChangesAsync(CancellationToken.None)).ShouldBeFalse();
        (await QueryAsync(db => db.Courses.CountAsync())).ShouldBe(1);
    }

    [DbFact]
    public async Task Creating_a_course_without_a_csrf_token_is_400()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;

        using var response = await client.PostAsync("/api/courses", new { code = "CS101", title = "Intro", credits = 10, departmentId = DepartmentId }, withCsrf: false);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await QueryAsync(db => db.Courses.CountAsync())).ShouldBe(0);
    }

    [DbFact]
    public async Task A_stale_cookie_cannot_create_a_course_once_the_global_role_is_gone_the_service_checks_the_database()
    {
        // The cookie still says CourseDirector (the claim is a coarse hint, refreshed every minute), but the database
        // no longer has a valid global role: the use case must refuse (403), not trust the claim.
        var (client, directorId) = await NewDirectorAsync();
        using var c = client;
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = await db.UserRoles.Where(r => r.UserId == directorId).ToListAsync();
            Factory.Clock.Advance(TimeSpan.FromSeconds(1));
            rows.ForEach(r => r.Revoke(Factory.Clock.UtcNow));
            await db.SaveChangesAsync();
        }

        using var response = await client.PostAsync("/api/courses", new { code = "CS101", title = "Intro", credits = 10, departmentId = DepartmentId });

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await BodyAsync(response)).GetProperty("code").GetString().ShouldBe("course_director.required");
        (await QueryAsync(db => db.Courses.CountAsync())).ShouldBe(0);
    }

    // ---------- create offering ----------

    [DbFact]
    public async Task Creating_an_offering_sets_the_director_and_adds_the_course_scope_row_in_one_go_and_audits_both()
    {
        var (client, directorId) = await NewDirectorAsync();
        using var c = client;
        var courseId = await CreateCourseAsync(client);

        using var response = await client.PostAsync($"/api/courses/{courseId}/offerings", new
        {
            academicYear = "2025/26",
            term = "Term 1",
            startDate = "2025-09-01",
            endDate = "2026-01-31",
            courseDirectorId = Guid.NewGuid(), // never taken from the body
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await BodyAsync(response);
        var offeringId = body.GetProperty("id").GetGuid();
        body.GetProperty("courseCode").GetString().ShouldBe("CS101");
        body.GetProperty("academicYear").GetString().ShouldBe("2025/26");
        body.GetProperty("startDate").GetString().ShouldBe("2025-09-01");

        var offering = await QueryAsync(db => db.CourseOfferings.AsNoTracking().SingleAsync());
        offering.CourseDirectorId.ShouldBe(directorId);
        offering.CourseId.ShouldBe(courseId);

        // The row the S5 link needs, valid now, keyed by the OFFERING (scope_id), assigned by the director.
        var row = await CourseRoleRowAsync(directorId, RoleNames.CourseDirector, offeringId);
        row.ScopeType.ShouldBe(ScopeType.Course);
        row.AssignedBy.ShouldBe(directorId);
        row.IsValidAt(Factory.Clock.UtcNow).ShouldBeTrue();

        var created = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.OfferingCreate));
        created.EntityId.ShouldBe(offeringId.ToString());
        created.UserId.ShouldBe(directorId);
        var assigned = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.RoleAssign));
        assigned.EntityId.ShouldBe(offeringId.ToString());
        JsonDocument.Parse(assigned.NewValues!).RootElement.GetProperty("role").GetString().ShouldBe(RoleNames.CourseDirector);
    }

    [DbFact]
    public async Task A_director_who_creates_a_course_and_an_offering_is_linked_to_it_and_sees_it_in_their_list()
    {
        var (client, directorId) = await NewDirectorAsync();
        using var c = client;
        var courseId = await CreateCourseAsync(client);
        var offeringId = await CreateOfferingAsync(client, courseId);

        // S5 link: allowed to staff the offering (director id + course-scope row).
        (await AccessAsync(directorId, offeringId, CourseAction.AssignStaff)).ShouldBe(CourseAccessDecision.Allowed);
        using var staff = await client.GetAsync($"/api/offerings/{offeringId}/staff");
        staff.StatusCode.ShouldBe(HttpStatusCode.OK);

        var list = await BodyAsync(await client.GetAsync("/api/director/offerings"));
        list.GetProperty("totalCount").GetInt32().ShouldBe(1);
        var item = list.GetProperty("items")[0];
        item.GetProperty("id").GetGuid().ShouldBe(offeringId);
        item.GetProperty("courseCode").GetString().ShouldBe("CS101");
    }

    [DbFact]
    public async Task A_course_without_offerings_links_the_director_to_nothing_yet()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;
        await CreateCourseAsync(client);

        var list = await BodyAsync(await client.GetAsync("/api/director/offerings"));

        list.GetProperty("totalCount").GetInt32().ShouldBe(0);
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.ScopeType == ScopeType.Course))).ShouldBe(0);
    }

    [DbFact]
    public async Task A_duplicate_offering_for_the_same_year_and_term_is_409_but_another_term_is_fine()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;
        var courseId = await CreateCourseAsync(client);
        await CreateOfferingAsync(client, courseId, "2025/26", "Term 1");

        using var duplicate = await client.PostAsync($"/api/courses/{courseId}/offerings",
            new { academicYear = "2025/26", term = "Term 1", startDate = "2025-09-01", endDate = "2026-01-31" });
        duplicate.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await BodyAsync(duplicate)).GetProperty("code").GetString().ShouldBe("offering.exists");

        await CreateOfferingAsync(client, courseId, "2025/26", "Term 2");
        await CreateOfferingAsync(client, courseId, "2026/27", "Term 1");
        (await QueryAsync(db => db.CourseOfferings.CountAsync())).ShouldBe(3);
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.ScopeType == ScopeType.Course))).ShouldBe(3);
    }

    [DbTheory]
    [InlineData("2025/27", "Term 1", "2025-09-01", "2026-01-31")] // not consecutive
    [InlineData("25/26", "Term 1", "2025-09-01", "2026-01-31")]
    [InlineData("2025-26", "Term 1", "2025-09-01", "2026-01-31")]
    [InlineData(null, "Term 1", "2025-09-01", "2026-01-31")]
    [InlineData("2025/26", null, "2025-09-01", "2026-01-31")]
    [InlineData("2025/26", "", "2025-09-01", "2026-01-31")]
    [InlineData("2025/26", "A term name that is too long", "2025-09-01", "2026-01-31")]
    [InlineData("2025/26", "Term 1", "2026-02-01", "2026-01-31")] // ends before it starts
    [InlineData("2025/26", "Term 1", null, "2026-01-31")]
    [InlineData("2025/26", "Term 1", "2025-09-01", null)]
    public async Task Invalid_offering_fields_are_400(string? academicYear, string? term, string? startDate, string? endDate)
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;
        var courseId = await CreateCourseAsync(client);

        using var response = await client.PostAsync($"/api/courses/{courseId}/offerings", new { academicYear, term, startDate, endDate });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await QueryAsync(db => db.CourseOfferings.CountAsync())).ShouldBe(0);
    }

    [DbFact]
    public async Task Another_directors_course_and_an_unknown_course_both_answer_404()
    {
        var (owner, _) = await NewDirectorAsync();
        using var ownerClient = owner;
        var (other, _) = await NewDirectorAsync("director.two@example.edu");
        using var otherClient = other;
        var courseId = await CreateCourseAsync(ownerClient);
        var body = new { academicYear = "2025/26", term = "Term 1", startDate = "2025-09-01", endDate = "2026-01-31" };

        using var foreign = await otherClient.PostAsync($"/api/courses/{courseId}/offerings", body);
        using var unknown = await otherClient.PostAsync($"/api/courses/{Guid.NewGuid()}/offerings", body);

        foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await QueryAsync(db => db.CourseOfferings.CountAsync())).ShouldBe(0);
    }

    [DbFact]
    public async Task Creating_an_offering_without_a_csrf_token_is_400()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;
        var courseId = await CreateCourseAsync(client);

        using var response = await client.PostAsync($"/api/courses/{courseId}/offerings",
            new { academicYear = "2025/26", term = "Term 1", startDate = "2025-09-01", endDate = "2026-01-31" }, withCsrf: false);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await QueryAsync(db => db.CourseOfferings.CountAsync())).ShouldBe(0);
    }

    // ---------- list ----------

    [DbFact]
    public async Task The_list_holds_only_the_offerings_of_courses_the_caller_directs_and_is_paged()
    {
        var (one, _) = await NewDirectorAsync();
        using var oneClient = one;
        var (two, _) = await NewDirectorAsync("director.two@example.edu");
        using var twoClient = two;
        var courseOne = await CreateCourseAsync(oneClient, "CS101");
        var courseTwo = await CreateCourseAsync(twoClient, "CS202");
        var first = await CreateOfferingAsync(oneClient, courseOne, "2025/26", "Term 1");
        var second = await CreateOfferingAsync(oneClient, courseOne, "2026/27", "Term 1");
        var foreign = await CreateOfferingAsync(twoClient, courseTwo);

        var mine = await BodyAsync(await oneClient.GetAsync("/api/director/offerings"));
        var ids = mine.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToList();
        ids.ShouldBe([second, first]); // newest academic year first
        ids.ShouldNotContain(foreign);

        var paged = await BodyAsync(await oneClient.GetAsync("/api/director/offerings?page=2&pageSize=1"));
        paged.GetProperty("totalCount").GetInt32().ShouldBe(2);
        paged.GetProperty("items").GetArrayLength().ShouldBe(1);
        paged.GetProperty("items")[0].GetProperty("id").GetGuid().ShouldBe(first);

        foreach (var url in new[] { "/api/director/offerings?pageSize=0", "/api/director/offerings?pageSize=101", "/api/director/offerings?page=0" })
        {
            using var bad = await oneClient.GetAsync(url);
            bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest, url);
        }
    }

    // ---------- who may call ----------

    [DbFact]
    public async Task Anonymous_gets_401_and_every_other_role_gets_403_on_every_course_director_route()
    {
        var (director, _) = await NewDirectorAsync();
        var courseId = await CreateCourseAsync(director);
        var offeringId = await CreateOfferingAsync(director, courseId);
        director.Dispose();
        var someUser = Guid.NewGuid();
        var routes = DirectorRoutes(courseId, offeringId, someUser);

        using var anonymous = NewClient();
        foreach (var (method, url, body) in routes)
        {
            using var response = await anonymous.SendAsync(method, url, body, withCsrf: false);
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, $"anonymous {method} {url}");
        }

        var coursesBefore = await QueryAsync(db => db.Courses.CountAsync());
        var offeringsBefore = await QueryAsync(db => db.CourseOfferings.CountAsync());
        var rolesBefore = await QueryAsync(db => db.UserRoles.CountAsync());
        var others = new[] { RoleNames.Student, RoleNames.TA, RoleNames.Lecturer, RoleNames.StudentsAdmin, RoleNames.SystemAdmin };
        foreach (var role in others)
        {
            using var client = (await NewUserLoggedInAsync($"{role.ToLowerInvariant()}@example.edu", role)).Client;
            foreach (var (method, url, body) in routes)
            {
                using var response = await client.SendAsync(method, url, body);
                response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{role}: {method} {url}");
            }
        }

        (await QueryAsync(db => db.Courses.CountAsync())).ShouldBe(coursesBefore);
        (await QueryAsync(db => db.CourseOfferings.CountAsync())).ShouldBe(offeringsBefore);
        (await QueryAsync(db => db.UserRoles.CountAsync())).ShouldBe(rolesBefore + others.Length); // only the global roles the test itself gave
    }

    /// <summary>Every Course Director route of S7 (method, url, body).</summary>
    internal static (HttpMethod Method, string Url, object? Body)[] DirectorRoutes(Guid courseId, Guid offeringId, Guid someUser) =>
    [
        (HttpMethod.Post, "/api/courses", new { code = "ZZ999", title = "Z", credits = 10, departmentId = Guid.NewGuid() }),
        (HttpMethod.Post, $"/api/courses/{courseId}/offerings", new { academicYear = "2030/31", term = "Term 1", startDate = "2030-09-01", endDate = "2031-01-31" }),
        (HttpMethod.Get, "/api/director/offerings", null),
        (HttpMethod.Get, "/api/staff-directory", null),
        (HttpMethod.Get, $"/api/offerings/{offeringId}/staff", null),
        (HttpMethod.Post, $"/api/offerings/{offeringId}/staff", new { userId = someUser, role = "TA" }),
        (HttpMethod.Delete, $"/api/offerings/{offeringId}/staff/{someUser}/TA", null),
    ];

    // ---------- helpers ----------

    private async Task<Guid> SeedProgrammeAsync(Guid departmentId, string code)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var programme = Programme.Create(departmentId, code, "Some Programme", ProgrammeLevel.UG);
        db.Programmes.Add(programme);
        await db.SaveChangesAsync();
        return programme.Id;
    }

    private async Task<Guid> SeedDepartmentAsync(string code)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var department = Department.Create(code, "Another Department", "Another Faculty", Factory.Clock.UtcNow);
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        return department.Id;
    }
}
