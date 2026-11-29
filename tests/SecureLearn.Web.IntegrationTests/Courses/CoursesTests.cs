using System.Globalization;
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
            departmentId = Guid.NewGuid(), // never taken from the body: the course gets the director's own department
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
            programmeId,
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await QueryAsync(db => db.Courses.AsNoTracking().SingleAsync())).ProgrammeId.ShouldBe(programmeId);
    }

    [DbFact]
    public async Task Unknown_programme_or_a_programme_of_another_department_is_400_and_nothing_is_stored()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;
        var otherDepartment = await SeedDepartmentAsync("EE");
        var foreignProgramme = await SeedProgrammeAsync(otherDepartment, "BENG-EE");

        var bodies = new object[]
        {
            new { code = "CS101", title = "Intro", credits = 10, programmeId = Guid.NewGuid() },
            new { code = "CS101", title = "Intro", credits = 10, programmeId = foreignProgramme },
        };
        foreach (var body in bodies)
        {
            using var response = await client.PostAsync("/api/courses", body);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, JsonSerializer.Serialize(body));
        }

        (await QueryAsync(db => db.Courses.CountAsync())).ShouldBe(0);
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.CourseCreate))).ShouldBe(0);
    }

    [DbFact]
    public async Task A_director_without_a_profile_department_gets_422_no_department_and_nothing_is_stored()
    {
        var (client, _) = await NewDirectorAsync(withDepartment: false);
        using var c = client;

        // A department sent by the client does not help: it is never read.
        using var response = await client.PostAsync("/api/courses", new { code = "CS101", title = "Intro", credits = 10 });

        response.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await BodyAsync(response)).GetProperty("code").GetString().ShouldBe("course_director.no_department");
        (await QueryAsync(db => db.Courses.CountAsync())).ShouldBe(0);
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.CourseCreate))).ShouldBe(0);
    }

    [DbFact]
    public async Task Me_shows_the_profile_department_of_the_director_and_nulls_when_there_is_none()
    {
        var (withDepartment, _) = await NewDirectorAsync();
        using var a = withDepartment;
        var (without, _) = await NewDirectorAsync("director.two@example.edu", withDepartment: false);
        using var b = without;

        var mine = await BodyAsync(await withDepartment.GetAsync("/api/me"));
        var none = await BodyAsync(await without.GetAsync("/api/me"));

        mine.GetProperty("departmentId").GetGuid().ShouldBe(DepartmentId);
        mine.GetProperty("departmentName").GetString().ShouldBe("Computer Science");
        none.GetProperty("departmentId").ValueKind.ShouldBe(JsonValueKind.Null);
        none.GetProperty("departmentName").ValueKind.ShouldBe(JsonValueKind.Null);
        none.GetProperty("mustChangePassword").GetBoolean().ShouldBeFalse();
    }

    [DbFact]
    public async Task A_course_always_gets_the_department_of_the_director_who_creates_it()
    {
        var otherDepartment = await SeedDepartmentAsync("EE");
        var (client, directorId) = await NewDirectorAsync();
        using var c = client;
        await SetDepartmentAsync(directorId, otherDepartment);

        using var response = await client.PostAsync("/api/courses", new { code = "EE101", title = "Circuits", credits = 10 });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await BodyAsync(response)).GetProperty("departmentId").GetGuid().ShouldBe(otherDepartment);
        (await QueryAsync(db => db.Courses.AsNoTracking().SingleAsync())).DepartmentId.ShouldBe(otherDepartment);
    }

    [DbFact]
    public async Task Invalid_course_fields_are_400()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;

        var rows = new (string? Code, string? Title, int? Credits)[]
        {
            (null, "Intro", 10),
            ("", "Intro", 10),
            ("CS 101", "Intro", 10),
            ("CS/101", "Intro", 10),
            ("THIS-CODE-IS-WAY-TOO-LONG", "Intro", 10),
            ("CS101", null, 10),
            ("CS101", "   ", 10),
            ("CS101", "Bad\u0007Title", 10),
            ("CS101", "Intro", 0),
            ("CS101", "Intro", 121),
            ("CS101", "Intro", null),
        };
        foreach (var (code, title, credits) in rows)
        {
            var row = $"code={code ?? "null"}, title={title ?? "null"}, credits={credits?.ToString(CultureInfo.InvariantCulture) ?? "null"}";
            using var response = await client.PostAsync("/api/courses", new { code, title, credits });

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, row);
            (await QueryAsync(db => db.Courses.CountAsync())).ShouldBe(0, row);
        }
    }

    [DbFact]
    public async Task A_too_long_title_and_a_too_long_description_are_400()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;

        foreach (var body in new object[]
                 {
                     new { code = "CS101", title = new string('t', 201), credits = 10 },
                     new { code = "CS101", title = "Intro", credits = 10, description = new string('d', 4001) },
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

        using var same = await client.PostAsync("/api/courses", new { code = "CS101", title = "Again", credits = 10 });
        using var lower = await client.PostAsync("/api/courses", new { code = "cs101", title = "Again", credits = 10 });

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

        using var response = await client.PostAsync("/api/courses", new { code = "CS101", title = "Again", credits = 10 });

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
            firstClient.PostAsync("/api/courses", new { code = "RACE1", title = "Race", credits = 10 }),
            secondClient.PostAsync("/api/courses", new { code = "RACE1", title = "Race", credits = 10 }));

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

        using var response = await client.PostAsync("/api/courses", new { code = "CS101", title = "Intro", credits = 10 }, withCsrf: false);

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

        using var response = await client.PostAsync("/api/courses", new { code = "CS101", title = "Intro", credits = 10 });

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
            term = "Semester 1",
            startDate = "2024-01-01", // dates are calculated from the semester: anything sent is ignored
            endDate = "2024-02-02",
            courseDirectorId = Guid.NewGuid(), // never taken from the body
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await BodyAsync(response);
        var offeringId = body.GetProperty("id").GetGuid();
        body.GetProperty("courseCode").GetString().ShouldBe("CS101");
        body.GetProperty("academicYear").GetString().ShouldBe("2025/26");
        body.GetProperty("term").GetString().ShouldBe("Semester 1");
        body.GetProperty("startDate").GetString().ShouldBe("2025-09-15");
        body.GetProperty("endDate").GetString().ShouldBe("2025-12-15");
        body.GetProperty("passingGrade").GetDecimal().ShouldBe(50m);
        body.GetProperty("weekCount").GetInt32().ShouldBe(12);
        var weeks = body.GetProperty("weeks");
        weeks.GetArrayLength().ShouldBe(12);
        weeks[0].GetProperty("number").GetInt32().ShouldBe(1);
        weeks[0].GetProperty("startDate").GetString().ShouldBe("2025-09-15");
        weeks[0].GetProperty("endDate").GetString().ShouldBe("2025-09-21");
        weeks[11].GetProperty("number").GetInt32().ShouldBe(12);
        weeks[11].GetProperty("startDate").GetString().ShouldBe("2025-12-01");
        weeks[11].GetProperty("endDate").GetString().ShouldBe("2025-12-07");

        var offering = await QueryAsync(db => db.CourseOfferings.AsNoTracking().SingleAsync());
        offering.CourseDirectorId.ShouldBe(directorId);
        offering.CourseId.ShouldBe(courseId);
        offering.StartDate.ShouldBe(new DateOnly(2025, 9, 15));
        offering.EndDate.ShouldBe(new DateOnly(2025, 12, 15));
        offering.PassingGrade.ShouldBe(50m);
        offering.WeekCount.ShouldBe(12);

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
        await CreateOfferingAsync(client, courseId, "2025/26", "Semester 1");

        using var duplicate = await client.PostAsync($"/api/courses/{courseId}/offerings",
            new { academicYear = "2025/26", term = "Semester 1" });
        duplicate.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await BodyAsync(duplicate)).GetProperty("code").GetString().ShouldBe("offering.exists");

        await CreateOfferingAsync(client, courseId, "2025/26", "Semester 2");
        await CreateOfferingAsync(client, courseId, "2026/27", "Semester 1");
        (await QueryAsync(db => db.CourseOfferings.CountAsync())).ShouldBe(3);
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.ScopeType == ScopeType.Course))).ShouldBe(3);
    }

    [DbFact]
    public async Task Invalid_offering_fields_are_400()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;
        var courseId = await CreateCourseAsync(client);

        var rows = new (string? AcademicYear, string? Term, double? PassingGrade)[]
        {
            ("2025/27", "Semester 1", null), // not consecutive
            ("25/26", "Semester 1", null),
            ("2025-26", "Semester 1", null),
            (null, "Semester 1", null),
            ("2025/26", null, null),
            ("2025/26", "", null),
            ("2025/26", "Term 1", null), // the old free-text term is gone
            ("2025/26", "Semester 3", null),
            ("2025/26", "semester 1", null),
            ("2025/26", "A term name that is too long", null),
            ("2025/26", "Semester 1", -1.0),
            ("2025/26", "Semester 1", 100.5),
            ("2025/26", "Semester 1", 50.123),
        };
        foreach (var (academicYear, term, passingGrade) in rows)
        {
            var row = $"academicYear={academicYear ?? "null"}, term={term ?? "null"}, passingGrade={passingGrade?.ToString(CultureInfo.InvariantCulture) ?? "null"}";
            using var response = await client.PostAsync($"/api/courses/{courseId}/offerings", new { academicYear, term, passingGrade });

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, row);
            (await QueryAsync(db => db.CourseOfferings.CountAsync())).ShouldBe(0, row);
        }
    }

    [DbFact]
    public async Task Semester_2_runs_from_15_January_to_15_April_of_the_second_year_and_may_set_its_own_passing_grade()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;
        var courseId = await CreateCourseAsync(client);

        using var response = await client.PostAsync($"/api/courses/{courseId}/offerings",
            new { academicYear = "2026/27", term = "Semester 2", passingGrade = 65.5 });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await BodyAsync(response);
        body.GetProperty("startDate").GetString().ShouldBe("2027-01-15");
        body.GetProperty("endDate").GetString().ShouldBe("2027-04-15");
        body.GetProperty("passingGrade").GetDecimal().ShouldBe(65.5m);
        (await QueryAsync(db => db.CourseOfferings.AsNoTracking().SingleAsync())).PassingGrade.ShouldBe(65.5m);
    }

    // ---------- passing grade ----------

    [DbFact]
    public async Task The_director_changes_the_passing_grade_and_it_is_audited_with_old_and_new_value()
    {
        var (client, directorId) = await NewDirectorAsync();
        using var c = client;
        var offeringId = await CreateOfferingAsync(client, await CreateCourseAsync(client));

        using var response = await client.SendAsync(Patch, $"/api/director/offerings/{offeringId}/passing-grade", new { passingGrade = 62.5 });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await BodyAsync(response)).GetProperty("passingGrade").GetDecimal().ShouldBe(62.5m);
        (await QueryAsync(db => db.CourseOfferings.AsNoTracking().SingleAsync())).PassingGrade.ShouldBe(62.5m);
        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.OfferingPassingGradeChange));
        audit.UserId.ShouldBe(directorId);
        audit.EntityId.ShouldBe(offeringId.ToString());
        JsonDocument.Parse(audit.NewValues!).RootElement.GetProperty("passingGrade").GetDecimal().ShouldBe(62.5m);
        JsonDocument.Parse(audit.OldValues!).RootElement.GetProperty("passingGrade").GetDecimal().ShouldBe(50m);
    }

    [DbFact]
    public async Task An_invalid_passing_grade_is_400_and_changes_nothing()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;
        var offeringId = await CreateOfferingAsync(client, await CreateCourseAsync(client));

        foreach (var passingGrade in new double?[] { -1.0, 100.01, 33.333, null })
        {
            var row = $"passingGrade={passingGrade?.ToString(CultureInfo.InvariantCulture) ?? "null"}";
            using var response = await client.SendAsync(Patch, $"/api/director/offerings/{offeringId}/passing-grade", new { passingGrade });

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, row);
            (await QueryAsync(db => db.CourseOfferings.AsNoTracking().SingleAsync())).PassingGrade.ShouldBe(50m, row);
            (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.OfferingPassingGradeChange))).ShouldBe(0, row);
        }
    }

    [DbFact]
    public async Task Another_director_gets_404_for_the_passing_grade_of_an_offering_they_do_not_direct()
    {
        var (owner, _) = await NewDirectorAsync();
        using var ownerClient = owner;
        var (other, _) = await NewDirectorAsync("director.two@example.edu");
        using var otherClient = other;
        var offeringId = await CreateOfferingAsync(ownerClient, await CreateCourseAsync(ownerClient));

        using var foreign = await otherClient.SendAsync(Patch, $"/api/director/offerings/{offeringId}/passing-grade", new { passingGrade = 10 });
        using var unknown = await otherClient.SendAsync(Patch, $"/api/director/offerings/{Guid.NewGuid()}/passing-grade", new { passingGrade = 10 });

        foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await QueryAsync(db => db.CourseOfferings.AsNoTracking().SingleAsync())).PassingGrade.ShouldBe(50m);
    }

    [DbFact]
    public async Task Changing_the_passing_grade_without_a_csrf_token_is_400()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;
        var offeringId = await CreateOfferingAsync(client, await CreateCourseAsync(client));

        using var response = await client.SendAsync(Patch, $"/api/director/offerings/{offeringId}/passing-grade", new { passingGrade = 10 }, withCsrf: false);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [DbFact]
    public async Task A_course_of_another_department_and_an_unknown_course_both_answer_404()
    {
        var (owner, _) = await NewDirectorAsync();
        using var ownerClient = owner;
        var otherDepartment = await SeedDepartmentAsync("EE");
        var (other, otherId) = await NewDirectorAsync("director.two@example.edu");
        using var otherClient = other;
        await SetDepartmentAsync(otherId, otherDepartment);
        var courseId = await CreateCourseAsync(ownerClient);
        var body = new { academicYear = "2025/26", term = "Semester 1" };

        using var foreign = await otherClient.PostAsync($"/api/courses/{courseId}/offerings", body);
        using var unknown = await otherClient.PostAsync($"/api/courses/{Guid.NewGuid()}/offerings", body);

        foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await BodyAsync(foreign)).GetProperty("code").GetString().ShouldBe("course.not_found");
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await QueryAsync(db => db.CourseOfferings.CountAsync(o => o.CourseId == courseId))).ShouldBe(0);
    }

    [DbFact]
    public async Task A_director_of_the_same_department_adds_an_offering_to_a_course_they_did_not_create_and_becomes_its_director()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var (owner, ownerId) = await NewDirectorAsync($"director.owner.{suffix}@example.edu");
        using var ownerClient = owner;
        var (colleague, colleagueId) = await NewDirectorAsync($"director.colleague.{suffix}@example.edu");
        using var colleagueClient = colleague;
        var courseId = await CreateCourseAsync(ownerClient, $"SD{suffix}".ToUpperInvariant());

        using var response = await colleagueClient.PostAsync($"/api/courses/{courseId}/offerings",
            new { academicYear = "2026/27", term = "Semester 1" });

        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        var offeringId = (await BodyAsync(response)).GetProperty("id").GetGuid();
        var offering = await QueryAsync(db => db.CourseOfferings.AsNoTracking().SingleAsync(o => o.Id == offeringId));
        offering.CourseId.ShouldBe(courseId);
        offering.CourseDirectorId.ShouldBe(colleagueId);
        offering.CourseDirectorId.ShouldNotBe(ownerId);
        (await CourseRoleRowAsync(colleagueId, RoleNames.CourseDirector, offeringId)).IsValidAt(Factory.Clock.UtcNow).ShouldBeTrue();

        // The colleague sees it in their own list; the creator (who is not its director) does not.
        var mine = await BodyAsync(await colleagueClient.GetAsync("/api/director/offerings?pageSize=100"));
        mine.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ShouldContain(offeringId);
        var owners = await BodyAsync(await ownerClient.GetAsync("/api/director/offerings?pageSize=100"));
        owners.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ShouldNotContain(offeringId);
    }

    [DbFact]
    public async Task A_director_of_another_department_gets_404_and_no_offering_is_stored()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var (owner, _) = await NewDirectorAsync($"director.owner.{suffix}@example.edu");
        using var ownerClient = owner;
        var otherDepartment = await SeedDepartmentAsync($"X{suffix}"[..9]);
        var (outsider, outsiderId) = await NewDirectorAsync($"director.outsider.{suffix}@example.edu");
        using var outsiderClient = outsider;
        await SetDepartmentAsync(outsiderId, otherDepartment);
        var courseId = await CreateCourseAsync(ownerClient, $"OD{suffix}".ToUpperInvariant());

        using var response = await outsiderClient.PostAsync($"/api/courses/{courseId}/offerings",
            new { academicYear = "2026/27", term = "Semester 1" });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await BodyAsync(response)).GetProperty("code").GetString().ShouldBe("course.not_found");
        (await QueryAsync(db => db.CourseOfferings.CountAsync(o => o.CourseId == courseId))).ShouldBe(0);
    }

    [DbFact]
    public async Task Creating_an_offering_without_a_csrf_token_is_400()
    {
        var (client, _) = await NewDirectorAsync();
        using var c = client;
        var courseId = await CreateCourseAsync(client);

        using var response = await client.PostAsync($"/api/courses/{courseId}/offerings",
            new { academicYear = "2025/26", term = "Semester 1" }, withCsrf: false);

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
        var first = await CreateOfferingAsync(oneClient, courseOne, "2025/26", "Semester 1");
        var second = await CreateOfferingAsync(oneClient, courseOne, "2026/27", "Semester 1");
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
        (HttpMethod.Post, "/api/courses", new { code = "ZZ999", title = "Z", credits = 10 }),
        (HttpMethod.Post, $"/api/courses/{courseId}/offerings", new { academicYear = "2030/31", term = "Semester 1" }),
        (HttpMethod.Get, "/api/director/offerings", null),
        (HttpMethod.Patch, $"/api/director/offerings/{offeringId}/passing-grade", new { passingGrade = 70 }),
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
