using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Courses;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Enrolments;

/// <summary>GET /api/departments (read-only; Course Director and System Admin).</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class DepartmentsTests(TestDatabaseFixture database) : CourseTestBase(database)
{
    private async Task SeedAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ee = Department.Create("EE", "Electrical Engineering", "Faculty of Engineering", Factory.Clock.UtcNow);
        var gone = Department.Create("OLD", "Closed Department", "Nowhere", Factory.Clock.UtcNow);
        gone.MarkDeleted(Factory.Clock.UtcNow);
        db.Departments.AddRange(ee, gone);
        await db.SaveChangesAsync(); // "CS" was seeded by the base class

        var cs = db.Departments.Single(d => d.Code == "CS");
        var deletedProgramme = Programme.Create(cs.Id, "OLD-CS", "Old Programme", ProgrammeLevel.UG);
        deletedProgramme.MarkDeleted(Factory.Clock.UtcNow);
        db.Programmes.AddRange(
            Programme.Create(cs.Id, "MSC-CS", "MSc Computer Science", ProgrammeLevel.PGT),
            Programme.Create(cs.Id, "BSC-CS", "BSc Computer Science", ProgrammeLevel.UG),
            Programme.Create(ee.Id, "BENG-EE", "BEng Electrical Engineering", ProgrammeLevel.UG),
            deletedProgramme,
            Programme.Create(gone.Id, "OLD-DEPT", "Programme Of A Closed Department", ProgrammeLevel.UG));
        await db.SaveChangesAsync();
    }

    [DbTheory]
    [InlineData(RoleNames.CourseDirector)]
    [InlineData(RoleNames.SystemAdmin)]
    public async Task A_course_director_or_system_admin_gets_departments_with_their_programmes_id_code_and_name_only(string role)
    {
        await SeedAsync();
        using var client = (await NewUserLoggedInAsync("reader@example.edu", role)).Client;

        using var response = await client.GetAsync("/api/departments");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync();
        var list = JsonDocument.Parse(text).RootElement;
        list.EnumerateArray().Select(d => d.GetProperty("code").GetString()).ShouldBe(["CS", "EE"]); // by code, deleted one hidden
        var cs = list[0];
        cs.EnumerateObject().Select(p => p.Name).Order().ShouldBe(["code", "id", "name", "programmes"]);
        cs.GetProperty("name").GetString().ShouldBe("Computer Science");
        cs.GetProperty("programmes").EnumerateArray().Select(p => p.GetProperty("code").GetString()).ShouldBe(["BSC-CS", "MSC-CS"]); // by code, deleted one hidden
        cs.GetProperty("programmes")[0].EnumerateObject().Select(p => p.Name).Order().ShouldBe(["code", "id", "name"]);
        list[1].GetProperty("programmes").GetArrayLength().ShouldBe(1);
        text.ShouldNotContain("Faculty");
        text.ShouldNotContain("Closed");
        text.ShouldNotContain("Old Programme");
    }

    [DbFact]
    public async Task The_returned_ids_can_be_used_to_create_a_course()
    {
        await SeedAsync();
        var (director, _) = await NewDirectorAsync();
        using var client = director;
        var list = await BodyAsync(await client.GetAsync("/api/departments"));
        var cs = list[0];

        using var response = await client.PostAsync("/api/courses", new
        {
            code = "CS500",
            title = "Advanced",
            credits = 10,
            departmentId = cs.GetProperty("id").GetGuid(),
            programmeId = cs.GetProperty("programmes")[0].GetProperty("id").GetGuid(),
        });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [DbFact]
    public async Task An_empty_database_gives_an_empty_list()
    {
        await Database.ResetAsync(); // the base class seeded one department; remove it (roles come back below)
        await TestAccounts.SeedRolesAsync(Factory);
        using var client = (await NewUserLoggedInAsync("reader@example.edu", RoleNames.CourseDirector)).Client;

        using var response = await client.GetAsync("/api/departments");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await BodyAsync(response)).GetArrayLength().ShouldBe(0);
    }

    [DbFact]
    public async Task Anonymous_gets_401_and_every_other_role_gets_403()
    {
        using var anonymous = NewClient();
        using var anonymousResponse = await anonymous.GetAsync("/api/departments");
        anonymousResponse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        foreach (var role in new[] { RoleNames.Student, RoleNames.TA, RoleNames.Lecturer, RoleNames.StudentsAdmin })
        {
            using var client = (await NewUserLoggedInAsync($"{role.ToLowerInvariant()}@example.edu", role)).Client;
            using var response = await client.GetAsync("/api/departments");
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, role);
        }
    }

    [DbFact]
    public async Task There_is_no_way_to_write_departments_or_programmes()
    {
        var (director, _) = await NewDirectorAsync();
        using var directorClient = director;
        var (admin, _) = await NewAdminAsync();
        using var adminClient = admin;
        var body = new { code = "ZZ", name = "Nope", faculty = "Nope" };

        foreach (var client in new[] { directorClient, adminClient })
        {
            foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
            {
                using var response = await client.SendAsync(method, "/api/departments", body);
                // 404 (the catch-all /api route) or 405: either way no write route exists and nothing is stored.
                response.StatusCode.ShouldBeOneOf(HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed);
            }

            using var byId = await client.SendAsync(HttpMethod.Delete, $"/api/departments/{DepartmentId}");
            byId.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        (await QueryAsync(db => db.Departments.CountAsync())).ShouldBe(1); // only the one the base class seeded
    }

    [DbFact]
    public async Task A_course_director_who_must_change_the_password_first_is_gated()
    {
        await TestAccounts.CreateWithTemporaryPasswordAsync(
            Factory, "tmp.director@example.edu", Factory.Clock.UtcNow.AddHours(72), fullName: "Tmp Director", roles: RoleNames.CourseDirector);
        using var client = NewClient();
        (await client.LoginAsync("tmp.director@example.edu", TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        using var response = await client.GetAsync("/api/departments");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await BodyAsync(response)).GetProperty("code").GetString().ShouldBe("password.change_required");
    }
}
