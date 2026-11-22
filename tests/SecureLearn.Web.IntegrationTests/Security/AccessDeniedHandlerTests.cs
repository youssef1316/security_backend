using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Auditing;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Security;

/// <summary>
/// The policies and the access-denied handler through the whole pipeline (real cookie login, real Postgres), using the
/// test-only <c>AuthzTestController</c>.
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class AccessDeniedHandlerTests(TestDatabaseFixture database) : AuthTestBase(database)
{
    private const string Password = TestAccounts.StrongPassword;

    private CourseWorld _world = null!;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _world = await CourseWorld.CreateAsync(Factory);
    }

    private async Task<ApiClient> LoginAsync(string email, WebApplicationFactory<Program>? factory = null)
    {
        var client = factory is null ? NewClient() : new ApiClient(factory);
        using var response = await client.LoginAsync(email, Password);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return client;
    }

    private Task<List<AuditLog>> DeniedRowsAsync() =>
        QueryAsync(db => db.AuditLogs.AsNoTracking().Where(a => a.Action == AuditActions.AccessDenied).OrderBy(a => a.Id).ToListAsync());

    private async Task<string> NewTaAsync(string email = "ta@example.edu")
    {
        var id = await _world.NewLoginUserAsync(email);
        await _world.GrantCourseAsync(id, RoleNames.TA, _world.OfferingA);
        return email;
    }

    private async Task<string> NewStudentAsync(string email = "student@example.edu")
    {
        var id = await _world.NewLoginUserAsync(email);
        await _world.GrantGlobalAsync(id, RoleNames.Student);
        await _world.EnrolAsync(id, _world.OfferingA);
        return email;
    }

    // ---------- success: nothing is logged ----------

    [DbFact]
    public async Task An_allowed_request_succeeds_and_writes_no_denial()
    {
        using var client = await LoginAsync(await NewTaAsync());

        using var response = await client.GetAsync($"/api/_authz/offerings/{_world.OfferingA}/upload");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await DeniedRowsAsync()).ShouldBeEmpty();
    }

    // ---------- 403: linked but not allowed ----------

    [DbFact]
    public async Task A_linked_user_who_may_not_do_the_action_gets_403_and_an_access_denied_audit_row()
    {
        using var client = await LoginAsync(await NewStudentAsync());
        var userId = (await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Email == "student@example.edu"))).Id;

        // The query string and an own correlation id are sent on purpose: only the id may be recorded, not the query.
        using var response = await client.GetAsync(
            $"/api/_authz/offerings/{_world.OfferingA}/upload?secret=hunter2",
            new Dictionary<string, string> { ["X-Correlation-ID"] = "corr-forbidden-0001" });

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var row = (await DeniedRowsAsync()).ShouldHaveSingleItem();
        row.UserId.ShouldBe(userId);
        row.EntityType.ShouldBe("offering");
        row.EntityId.ShouldBe(_world.OfferingA.ToString());
        row.CorrelationId.ShouldBe("corr-forbidden-0001");
        row.OldValues.ShouldBeNull();

        var values = JsonDocument.Parse(row.NewValues!).RootElement;
        values.GetProperty("status").GetInt32().ShouldBe(403);
        values.GetProperty("method").GetString().ShouldBe("GET");
        values.GetProperty("route").GetString().ShouldBe("api/_authz/offerings/{offeringId:guid}/upload");
        values.GetProperty("policy").GetString().ShouldBe("CourseAction:UploadMaterial");
        values.GetProperty("requirement").GetString().ShouldBe("CourseScope(UploadMaterial)");
        values.GetProperty("reason").GetString().ShouldBe("course.forbidden");
        row.NewValues!.ShouldNotContain("hunter2");
        row.NewValues!.ShouldNotContain("secret");
    }

    [DbFact]
    public async Task A_role_policy_failure_is_403_and_the_audit_row_names_the_policy_and_roles()
    {
        using var client = await LoginAsync(await NewStudentAsync());

        using var response = await client.GetAsync("/api/_authz/staff");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var row = (await DeniedRowsAsync()).ShouldHaveSingleItem();
        row.EntityType.ShouldBe("endpoint");
        row.EntityId.ShouldBeNull();
        var values = JsonDocument.Parse(row.NewValues!).RootElement;
        values.GetProperty("policy").GetString().ShouldBe("CourseStaff");
        values.GetProperty("requirement").GetString().ShouldBe("Roles(TA|Lecturer)");
        values.GetProperty("reason").GetString().ShouldBe("policy");
    }

    [DbFact]
    public async Task The_status_of_a_403_is_unchanged_and_the_body_has_the_correlation_id_and_no_internals()
    {
        using var client = await LoginAsync(await NewStudentAsync());

        using var response = await client.GetAsync("/api/_authz/system-admin");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        response.Headers.Contains("X-Correlation-ID").ShouldBeTrue();
        response.Headers.Contains("Location").ShouldBeFalse(); // a status code, never a redirect to a login page
        var text = await response.Content.ReadAsStringAsync();
        text.ShouldNotContain("SystemAdmin");
        text.ShouldNotContain("Roles(");
    }

    [DbFact]
    public async Task System_admins_and_students_admins_get_403_on_a_course_route()
    {
        var sysAdmin = await _world.NewLoginUserAsync("sysadmin@example.edu");
        await _world.GrantGlobalAsync(sysAdmin, RoleNames.SystemAdmin);
        var studentsAdmin = await _world.NewLoginUserAsync("sa@example.edu");
        await _world.GrantGlobalAsync(studentsAdmin, RoleNames.StudentsAdmin);

        foreach (var email in new[] { "sysadmin@example.edu", "sa@example.edu" })
        {
            using var client = await LoginAsync(email);
            foreach (var path in new[] { "content", "upload", "publish" })
            {
                using var response = await client.GetAsync($"/api/_authz/offerings/{_world.OfferingA}/{path}");
                response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, $"{email} {path}");
            }
        }

        (await DeniedRowsAsync()).Count.ShouldBe(6);
    }

    [DbFact]
    public async Task Every_role_policy_admits_its_role_and_refuses_the_others()
    {
        var routes = new Dictionary<string, string[]>
        {
            ["student"] = [RoleNames.Student],
            ["staff"] = [RoleNames.TA, RoleNames.Lecturer],
            ["lecturer"] = [RoleNames.Lecturer],
            ["director"] = [RoleNames.CourseDirector],
            ["students-admin"] = [RoleNames.StudentsAdmin],
            ["system-admin"] = [RoleNames.SystemAdmin],
        };

        foreach (var role in RoleNames.All)
        {
            var email = $"{role.ToLowerInvariant()}@example.edu";
            var id = await _world.NewLoginUserAsync(email);
            if (role is RoleNames.TA or RoleNames.Lecturer or RoleNames.CourseDirector)
            {
                await _world.GrantCourseAsync(id, role, _world.OfferingA); // a course role, as the real data will have it
            }
            else
            {
                await _world.GrantGlobalAsync(id, role);
            }

            using var client = await LoginAsync(email);
            foreach (var (route, allowed) in routes)
            {
                using var response = await client.GetAsync($"/api/_authz/{route}");
                response.StatusCode.ShouldBe(
                    allowed.Contains(role) ? HttpStatusCode.OK : HttpStatusCode.Forbidden, $"{role} on /{route}");
            }
        }
    }

    [DbFact]
    public async Task A_course_action_on_a_route_without_an_offering_id_is_denied()
    {
        using var client = await LoginAsync(await NewTaAsync());

        using var response = await client.GetAsync("/api/_authz/no-offering-in-route");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var row = (await DeniedRowsAsync()).ShouldHaveSingleItem();
        JsonDocument.Parse(row.NewValues!).RootElement.GetProperty("reason").GetString().ShouldBe("course.check_not_possible");
    }

    // ---------- 404: not linked ----------

    [DbFact]
    public async Task A_user_not_linked_to_the_offering_gets_404_and_it_is_audited()
    {
        using var client = await LoginAsync(await NewTaAsync()); // TA of A only

        using var response = await client.GetAsync($"/api/_authz/offerings/{_world.OfferingB}/content");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var row = (await DeniedRowsAsync()).ShouldHaveSingleItem();
        row.EntityId.ShouldBe(_world.OfferingB.ToString());
        var values = JsonDocument.Parse(row.NewValues!).RootElement;
        values.GetProperty("status").GetInt32().ShouldBe(404);
        values.GetProperty("reason").GetString().ShouldBe("course.not_linked");
    }

    [DbFact]
    public async Task The_404_for_an_existing_offering_is_identical_to_the_404_for_one_that_does_not_exist()
    {
        using var client = await LoginAsync(await NewTaAsync()); // not linked to B; B exists
        var missing = Guid.NewGuid();

        using var existing = await client.GetAsync($"/api/_authz/offerings/{_world.OfferingB}/content");
        using var absent = await client.GetAsync($"/api/_authz/offerings/{missing}/content");

        existing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        absent.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var a = await Fingerprint(existing);
        var b = await Fingerprint(absent);
        a.ShouldBe(b);
        var existingText = await existing.Content.ReadAsStringAsync();
        existingText.ShouldNotContain(_world.OfferingB.ToString());
        existingText.ShouldNotContain("linked");
        existingText.ShouldNotContain("exist");
        existing.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");

        // Both are recorded identically for the administrators (and the audit row never reaches the caller).
        var rows = await DeniedRowsAsync();
        rows.Count.ShouldBe(2);
        rows.ShouldAllBe(r => r.NewValues!.Contains("course.not_linked", StringComparison.Ordinal));
    }

    [DbFact]
    public async Task A_student_who_withdrew_gets_404_on_the_offering()
    {
        var email = await NewStudentAsync();
        using var client = await LoginAsync(email);
        (await client.GetAsync($"/api/_authz/offerings/{_world.OfferingA}/content")).StatusCode.ShouldBe(HttpStatusCode.OK);

        await WithdrawAsync("student@example.edu");

        using var response = await client.GetAsync($"/api/_authz/offerings/{_world.OfferingA}/content");
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [DbFact]
    public async Task A_revoked_ta_gets_404_on_the_next_request_even_though_the_session_still_has_the_role_claim()
    {
        var email = await NewTaAsync();
        using var client = await LoginAsync(email);
        (await client.GetAsync($"/api/_authz/offerings/{_world.OfferingA}/upload")).StatusCode.ShouldBe(HttpStatusCode.OK);

        Factory.Clock.Advance(TimeSpan.FromSeconds(5));
        var id = (await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Email == email))).Id;
        await _world.RevokeCourseRoleAsync(id, RoleNames.TA, _world.OfferingA);
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));

        // The cookie's role claim is stale (refreshed about once a minute); the database check is not.
        using var response = await client.GetAsync($"/api/_authz/offerings/{_world.OfferingA}/upload");
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---------- anonymous 401: no audit flood ----------

    [DbFact]
    public async Task Anonymous_callers_get_401_and_nothing_is_written_to_the_audit_log()
    {
        using var client = NewClient();

        foreach (var path in new[]
                 {
                     $"/api/_authz/offerings/{_world.OfferingA}/content", "/api/_authz/staff", "/api/_authz/open",
                     "/api/no-such-route", "/api/another/unknown/path",
                 })
        {
            using var response = await client.GetAsync(path);
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized, path);
            response.Headers.Contains("Location").ShouldBeFalse();
        }

        (await QueryAsync(db => db.AuditLogs.CountAsync())).ShouldBe(0);
    }

    [DbFact]
    public async Task A_signed_in_user_on_an_unknown_route_gets_404_without_an_audit_row()
    {
        using var client = await LoginAsync(await NewTaAsync());

        using var response = await client.GetAsync("/api/no-such-route");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await DeniedRowsAsync()).ShouldBeEmpty();
    }

    [DbFact]
    public async Task The_fallback_policy_still_lets_any_signed_in_user_through()
    {
        using var client = await LoginAsync(await NewStudentAsync());

        (await client.GetAsync("/api/_authz/open")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // ---------- failures inside the checks ----------

    [DbFact]
    public async Task An_exception_inside_the_access_check_denies_with_403_and_never_leaks_the_message()
    {
        var email = await NewTaAsync();
        using var broken = Factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<ICourseAccessService>();
            services.AddScoped<ICourseAccessService, ThrowingAccessService>();
        }));
        using var client = await LoginAsync(email, broken);

        using var response = await client.GetAsync($"/api/_authz/offerings/{_world.OfferingA}/content");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.Content.ReadAsStringAsync()).ShouldNotContain(ThrowingAccessService.SecretMessage);
        var row = (await DeniedRowsAsync()).ShouldHaveSingleItem();
        JsonDocument.Parse(row.NewValues!).RootElement.GetProperty("reason").GetString().ShouldBe("course.check_failed");
        row.NewValues!.ShouldNotContain(ThrowingAccessService.SecretMessage);
    }

    [DbFact]
    public async Task A_failing_audit_write_does_not_change_the_refusal()
    {
        var email = await NewStudentAsync();
        using var broken = Factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            // Login itself needs the real audit logger, so only break it for denials: wrap the real one.
            services.RemoveAll<IAuditLogger>();
            services.AddScoped<IAuditLogger, FailOnAccessDeniedAuditLogger>();
        }));
        using var client = await LoginAsync(email, broken);

        using var forbidden = await client.GetAsync($"/api/_authz/offerings/{_world.OfferingA}/upload");
        using var notLinked = await client.GetAsync($"/api/_authz/offerings/{_world.OfferingB}/content");

        forbidden.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        notLinked.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await DeniedRowsAsync()).ShouldBeEmpty();
    }

    // ---------- helpers ----------

    // Everything except ids that differ per request (correlation id, trace id).
    private static async Task<string> Fingerprint(HttpResponseMessage response)
    {
        var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        var fields = json.EnumerateObject()
            .Where(p => p.Name is not ("correlationId" or "traceId"))
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => $"{p.Name}={p.Value}");
        return $"{(int)response.StatusCode}|{response.Content.Headers.ContentType}|{string.Join(";", fields)}";
    }

    private async Task WithdrawAsync(string email)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var student = await db.Users.SingleAsync(u => u.Email == email);
        var enrolment = await db.Enrolments.SingleAsync(e => e.StudentId == student.Id);
        enrolment.ChangeStatus(EnrolmentStatus.Withdrawn);
        await db.SaveChangesAsync();
    }

    private sealed class ThrowingAccessService : ICourseAccessService
    {
        public const string SecretMessage = "internal-database-detail-xyz";

        public Task<CourseAccessDecision> CheckAsync(Guid userId, Guid offeringId, CourseAction action, CancellationToken cancellationToken) =>
            throw new InvalidOperationException(SecretMessage);
    }

    // Behaves like the real logger except that it throws when asked to write an access.denied row.
    private sealed class FailOnAccessDeniedAuditLogger(
        AppDbContext db, IServiceScopeFactory scopes, ICurrentUser user, IClientContext client, IClock clock)
        : IAuditLogger
    {
        private readonly AuditLogger _real = new(db, scopes, user, client, clock);

        public void Add(AuditEntry entry) => _real.Add(entry);

        public Task WriteNowAsync(AuditEntry entry, CancellationToken cancellationToken) =>
            entry.Action == AuditActions.AccessDenied
                ? throw new InvalidOperationException("audit store is down")
                : _real.WriteNowAsync(entry, cancellationToken);
    }
}
