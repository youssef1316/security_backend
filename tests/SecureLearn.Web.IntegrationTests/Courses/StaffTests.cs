using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Enums;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Courses;

/// <summary>GET/POST/DELETE /api/offerings/{offeringId}/staff.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class StaffTests(TestDatabaseFixture database) : CourseTestBase(database)
{
    private ApiClient _director = null!;
    private Guid _directorId;
    private Guid _offeringId;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        (_director, _directorId) = await NewDirectorAsync();
        var courseId = await CreateCourseAsync(_director);
        _offeringId = await CreateOfferingAsync(_director, courseId);
    }

    public override Task DisposeAsync()
    {
        _director.Dispose();
        return base.DisposeAsync();
    }

    private Task<HttpResponseMessage> AssignAsync(Guid userId, string? role, DateTimeOffset? validUntil = null, Guid? offeringId = null, ApiClient? client = null) =>
        (client ?? _director).PostAsync($"/api/offerings/{offeringId ?? _offeringId}/staff", new { userId, role, validUntil });

    // ---------- assign ----------

    [DbTheory]
    [InlineData(RoleNames.TA)]
    [InlineData(RoleNames.Lecturer)]
    public async Task A_director_assigns_a_ta_or_lecturer_who_holds_the_marker_and_it_is_audited(string role)
    {
        var tessId = await NewStaffCandidateAsync("tess@example.edu", role);

        using var response = await AssignAsync(tessId, role);

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var body = await BodyAsync(response);
        body.GetProperty("userId").GetGuid().ShouldBe(tessId);
        body.GetProperty("role").GetString().ShouldBe(role);
        body.GetProperty("fullName").GetString().ShouldBe("Tess Assistant");
        body.TryGetProperty("email", out _).ShouldBeFalse();

        var row = await CourseRoleRowAsync(tessId, role, _offeringId);
        row.ScopeType.ShouldBe(ScopeType.Course);
        row.AssignedBy.ShouldBe(_directorId);
        row.ValidUntil.ShouldBeNull();
        row.IsValidAt(Factory.Clock.UtcNow).ShouldBeTrue();

        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.StaffAssign));
        audit.UserId.ShouldBe(_directorId);
        audit.EntityType.ShouldBe("offering");
        audit.EntityId.ShouldBe(_offeringId.ToString());
        var values = JsonDocument.Parse(audit.NewValues!).RootElement;
        values.GetProperty("userId").GetGuid().ShouldBe(tessId);
        values.GetProperty("role").GetString().ShouldBe(role);

        // The new staff member really is linked, with the TA / Lecturer powers of the matrix.
        (await AccessAsync(tessId, _offeringId, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.Allowed);
        (await AccessAsync(tessId, _offeringId, CourseAction.AssignStaff)).ShouldBe(CourseAccessDecision.Forbidden);
    }

    [DbFact]
    public async Task A_director_cannot_assign_any_role_other_than_ta_or_lecturer()
    {
        // Even someone who really holds that global role, and even the director themself: the role field decides.
        var candidateId = await TestAccounts.CreateAsync(
            Factory, "multi@example.edu", TestAccounts.StrongPassword, "Many Roles", true,
            RoleNames.TA, RoleNames.Student, RoleNames.CourseDirector, RoleNames.StudentsAdmin, RoleNames.SystemAdmin);
        var rowsBefore = await QueryAsync(db => db.UserRoles.CountAsync());

        foreach (var role in new string?[] { "CourseDirector", "StudentsAdmin", "SystemAdmin", "Student", "Wizard", "ta", "", null })
        {
            var row = $"role={role ?? "null"}";
            using var response = await AssignAsync(candidateId, role);
            using var self = await AssignAsync(_directorId, role);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, row);
            self.StatusCode.ShouldBe(HttpStatusCode.BadRequest, row);
            (await BodyAsync(response)).GetProperty("errors").TryGetProperty("role", out _).ShouldBeTrue(row);
            (await QueryAsync(db => db.UserRoles.CountAsync())).ShouldBe(rowsBefore, row); // nothing written
            (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.StaffAssign))).ShouldBe(0, row);
        }
    }

    [DbFact]
    public async Task A_missing_or_empty_user_id_and_a_past_or_present_valid_until_are_400()
    {
        var tessId = await NewStaffCandidateAsync("tess@example.edu");

        using var noUser = await _director.PostAsync($"/api/offerings/{_offeringId}/staff", new { role = "TA" });
        using var emptyUser = await AssignAsync(Guid.Empty, "TA");
        using var past = await AssignAsync(tessId, "TA", Factory.Clock.UtcNow.AddMinutes(-5));
        using var now = await AssignAsync(tessId, "TA", Factory.Clock.UtcNow);

        foreach (var response in new[] { noUser, emptyUser, past, now })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        (await BodyAsync(past)).GetProperty("errors").TryGetProperty("validUntil", out _).ShouldBeTrue();
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.ScopeType == ScopeType.Course && r.UserId == tessId))).ShouldBe(0);
    }

    [DbFact]
    public async Task Someone_who_cannot_be_staffed_is_one_and_the_same_404_so_the_route_reveals_nothing_about_accounts()
    {
        var studentOnly = await NewStaffCandidateAsync("student@example.edu", RoleNames.Student);
        var noMarker = await NewStaffCandidateAsync("nomarker@example.edu", RoleNames.Lecturer); // holds Lecturer, asked as TA
        var inactive = await NewStaffCandidateAsync("gone@example.edu", RoleNames.TA, active: false);
        var admin = await TestAccounts.CreateAsync(Factory, "admin.ta@example.edu", TestAccounts.StrongPassword, "Admin Ta", true, RoleNames.TA, RoleNames.SystemAdmin);
        var studentsAdmin = await TestAccounts.CreateAsync(Factory, "sa.ta@example.edu", TestAccounts.StrongPassword, "Sa Ta", true, RoleNames.TA, RoleNames.StudentsAdmin);

        var codes = new List<string>();
        foreach (var userId in new[] { studentOnly, noMarker, inactive, admin, studentsAdmin, Guid.NewGuid() })
        {
            using var response = await AssignAsync(userId, "TA");
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound, userId.ToString());
            codes.Add((await BodyAsync(response)).GetProperty("code").GetString()!);
        }

        codes.Distinct().ShouldBe(["staff.target_not_found"]);
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.ScopeType == ScopeType.Course && r.UserId != _directorId))).ShouldBe(0);
    }

    [DbFact]
    public async Task A_global_marker_that_has_expired_does_not_count()
    {
        var tessId = await TestAccounts.CreateAsync(Factory, "tess@example.edu", TestAccounts.StrongPassword, "Tess Assistant", true);
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SecureLearn.Infrastructure.Persistence.AppDbContext>();
            var roleId = await db.Roles.Where(r => r.Name == RoleNames.TA).Select(r => r.Id).SingleAsync();
            var row = SecureLearn.Domain.Entities.UserRole.Global(tessId, roleId, null, Factory.Clock.UtcNow.AddDays(-30));
            row.Revoke(Factory.Clock.UtcNow.AddDays(-1));
            db.UserRoles.Add(row);
            await db.SaveChangesAsync();
        }

        using var response = await AssignAsync(tessId, "TA");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [DbFact]
    public async Task Assigning_the_same_role_twice_is_409_but_ta_and_lecturer_can_both_be_held()
    {
        var tessId = await TestAccounts.CreateAsync(
            Factory, "tess@example.edu", TestAccounts.StrongPassword, "Tess Assistant", true, RoleNames.TA, RoleNames.Lecturer);
        (await AssignAsync(tessId, "TA")).StatusCode.ShouldBe(HttpStatusCode.Created);

        using var twice = await AssignAsync(tessId, "TA");
        using var other = await AssignAsync(tessId, "Lecturer");

        twice.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await BodyAsync(twice)).GetProperty("code").GetString().ShouldBe("staff.already_assigned");
        other.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.UserId == tessId && r.ScopeType == ScopeType.Course))).ShouldBe(2);
    }

    [DbFact]
    public async Task Assigning_without_a_csrf_token_is_400()
    {
        var tessId = await NewStaffCandidateAsync("tess@example.edu");

        using var response = await _director.PostAsync($"/api/offerings/{_offeringId}/staff", new { userId = tessId, role = "TA" }, withCsrf: false);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.UserId == tessId && r.ScopeType == ScopeType.Course))).ShouldBe(0);
    }

    // ---------- validity window ----------

    [DbFact]
    public async Task A_valid_until_ends_the_assignment_by_itself_and_the_person_can_be_assigned_again()
    {
        var tessId = await NewStaffCandidateAsync("tess@example.edu");
        using var response = await AssignAsync(tessId, "TA", Factory.Clock.UtcNow.AddHours(1));
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await AccessAsync(tessId, _offeringId, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.Allowed);
        (await BodyAsync(await _director.GetAsync($"/api/offerings/{_offeringId}/staff"))).GetArrayLength().ShouldBe(1);

        Factory.Clock.Advance(TimeSpan.FromHours(2));

        (await AccessAsync(tessId, _offeringId, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.NotLinked);
        (await BodyAsync(await _director.GetAsync($"/api/offerings/{_offeringId}/staff"))).GetArrayLength().ShouldBe(0);

        // The old row is reinstated (the key is user + role + offering): still one row, a fresh open-ended window.
        using var again = await AssignAsync(tessId, "TA");
        again.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.UserId == tessId && r.ScopeType == ScopeType.Course))).ShouldBe(1);
        (await CourseRoleRowAsync(tessId, RoleNames.TA, _offeringId)).ValidUntil.ShouldBeNull();
        (await AccessAsync(tessId, _offeringId, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.Allowed);
    }

    // ---------- D44 no self-grading ----------

    [DbTheory]
    [InlineData(EnrolmentStatus.Active)]
    [InlineData(EnrolmentStatus.Completed)]
    public async Task A_person_who_is_an_active_or_completed_student_of_the_offering_cannot_also_be_staff_on_it_409(EnrolmentStatus status)
    {
        var tessId = await TestAccounts.CreateAsync(
            Factory, "tess@example.edu", TestAccounts.StrongPassword, "Tess Assistant", true, RoleNames.TA, RoleNames.Student);
        await EnrolAsync(tessId, _offeringId, status);

        using var response = await AssignAsync(tessId, "TA");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await BodyAsync(response)).GetProperty("code").GetString().ShouldBe("staff.self_grading");
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.UserId == tessId && r.ScopeType == ScopeType.Course))).ShouldBe(0);
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.StaffAssign))).ShouldBe(0);
    }

    [DbFact]
    public async Task A_withdrawn_student_of_the_offering_and_a_student_of_another_offering_may_be_staff_here()
    {
        var withdrawn = await TestAccounts.CreateAsync(
            Factory, "withdrawn@example.edu", TestAccounts.StrongPassword, "Wendy Withdrawn", true, RoleNames.TA, RoleNames.Student);
        await EnrolAsync(withdrawn, _offeringId, EnrolmentStatus.Withdrawn);
        var elsewhere = await TestAccounts.CreateAsync(
            Factory, "elsewhere@example.edu", TestAccounts.StrongPassword, "Eve Elsewhere", true, RoleNames.TA, RoleNames.Student);
        var secondCourse = await CreateCourseAsync(_director, "CS202");
        var otherOffering = await CreateOfferingAsync(_director, secondCourse);
        await EnrolAsync(elsewhere, otherOffering);

        (await AssignAsync(withdrawn, "TA")).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await AssignAsync(elsewhere, "TA")).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    // ---------- list ----------

    [DbFact]
    public async Task The_list_shows_current_staff_with_name_and_university_id_but_never_an_email()
    {
        var tess = await NewStaffCandidateAsync("tess@example.edu", RoleNames.TA, "Tess Assistant");
        var leo = await NewStaffCandidateAsync("leo@example.edu", RoleNames.Lecturer, "Leo Lecturer");
        await AssignAsync(tess, "TA");
        await AssignAsync(leo, "Lecturer");

        using var response = await _director.GetAsync($"/api/offerings/{_offeringId}/staff");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync();
        text.ShouldNotContain("@example.edu");
        var items = JsonDocument.Parse(text).RootElement.EnumerateArray().ToList();
        items.Select(i => i.GetProperty("fullName").GetString()).ShouldBe(["Leo Lecturer", "Tess Assistant"]);
        items.Select(i => i.GetProperty("role").GetString()).ShouldBe(["Lecturer", "TA"]);
    }

    // ---------- revoke ----------

    [DbFact]
    public async Task Revoking_ends_the_assignment_now_keeps_the_row_audits_and_the_ta_loses_access_at_once()
    {
        var tessId = await NewStaffCandidateAsync("tess@example.edu");
        await AssignAsync(tessId, "TA");
        using var tess = NewClient();
        (await tess.LoginAsync("tess@example.edu", TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        (await AccessAsync(tessId, _offeringId, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.Allowed);
        var meBefore = await BodyAsync(await tess.GetAsync("/api/me"));
        meBefore.GetProperty("roles").EnumerateArray()
            .Any(r => r.GetProperty("role").GetString() == "TA" && r.GetProperty("scopeType").GetString() == "course").ShouldBeTrue();

        Factory.Clock.Advance(TimeSpan.FromSeconds(5)); // the revoke instant must be after the assignment instant
        using var response = await _director.DeleteAsync($"/api/offerings/{_offeringId}/staff/{tessId}/TA");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var row = await CourseRoleRowAsync(tessId, RoleNames.TA, _offeringId); // the row stays
        row.ValidUntil.ShouldBe(Factory.Clock.UtcNow);
        row.IsValidAt(Factory.Clock.UtcNow).ShouldBeFalse();

        // Immediate: the next request already sees no link (the check reads the database every time) ...
        (await AccessAsync(tessId, _offeringId, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.NotLinked);
        // ... and /api/me, which lists only roles valid now, no longer shows the course role.
        var meAfter = await BodyAsync(await tess.GetAsync("/api/me"));
        meAfter.GetProperty("roles").EnumerateArray().Any(r => r.GetProperty("scopeType").GetString() == "course").ShouldBeFalse();
        // The session itself is NOT revoked (D55): the person may still be staff on other offerings.
        (await tess.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.OK);

        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.StaffRevoke));
        audit.UserId.ShouldBe(_directorId);
        audit.EntityId.ShouldBe(_offeringId.ToString());
        JsonDocument.Parse(audit.OldValues!).RootElement.GetProperty("assignment").GetString().ShouldBe($"{tessId}/TA");

        (await BodyAsync(await _director.GetAsync($"/api/offerings/{_offeringId}/staff"))).GetArrayLength().ShouldBe(0);
        (await QueryAsync(db => db.UserSessions.CountAsync(s => s.UserId == tessId && s.RevokedAt == null))).ShouldBe(1);
    }

    [DbFact]
    public async Task Revoking_a_person_who_is_not_staff_there_is_404_and_a_revoke_of_another_role_is_400_and_a_second_revoke_is_404()
    {
        var tessId = await NewStaffCandidateAsync("tess@example.edu");
        await AssignAsync(tessId, "TA");

        using var notLecturer = await _director.DeleteAsync($"/api/offerings/{_offeringId}/staff/{tessId}/Lecturer");
        using var stranger = await _director.DeleteAsync($"/api/offerings/{_offeringId}/staff/{Guid.NewGuid()}/TA");
        notLecturer.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        stranger.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        foreach (var role in new[] { "CourseDirector", "StudentsAdmin", "SystemAdmin", "Student", "Wizard", "ta" })
        {
            using var response = await _director.DeleteAsync($"/api/offerings/{_offeringId}/staff/{_directorId}/{role}");
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, role);
        }

        // The director's own link was never touched by those attempts.
        (await AccessAsync(_directorId, _offeringId, CourseAction.AssignStaff)).ShouldBe(CourseAccessDecision.Allowed);

        Factory.Clock.Advance(TimeSpan.FromSeconds(5));
        (await _director.DeleteAsync($"/api/offerings/{_offeringId}/staff/{tessId}/TA")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var second = await _director.DeleteAsync($"/api/offerings/{_offeringId}/staff/{tessId}/TA");
        second.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [DbFact]
    public async Task Revoking_without_a_csrf_token_is_400_and_changes_nothing()
    {
        var tessId = await NewStaffCandidateAsync("tess@example.edu");
        await AssignAsync(tessId, "TA");

        using var response = await _director.SendAsync(HttpMethod.Delete, $"/api/offerings/{_offeringId}/staff/{tessId}/TA", withCsrf: false);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await AccessAsync(tessId, _offeringId, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.Allowed);
    }

    // ---------- another director's offering ----------

    [DbFact]
    public async Task The_director_of_course_A_cannot_list_assign_or_revoke_staff_on_the_offering_of_course_B_404()
    {
        var (other, _) = await NewDirectorAsync("director.two@example.edu");
        using var otherClient = other;
        var courseB = await CreateCourseAsync(otherClient, "CS202");
        var offeringB = await CreateOfferingAsync(otherClient, courseB);
        var tessId = await NewStaffCandidateAsync("tess@example.edu");
        await AssignAsync(tessId, "TA", offeringId: offeringB, client: otherClient);

        using var list = await _director.GetAsync($"/api/offerings/{offeringB}/staff");
        using var assign = await AssignAsync(tessId, "Lecturer", offeringId: offeringB);
        using var revoke = await _director.DeleteAsync($"/api/offerings/{offeringB}/staff/{tessId}/TA");
        using var unknown = await _director.GetAsync($"/api/offerings/{Guid.NewGuid()}/staff");

        foreach (var response in new[] { list, assign, revoke, unknown })
        {
            response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        // B's staff is unchanged and A got nothing.
        (await AccessAsync(tessId, offeringB, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.Allowed);
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.UserId == tessId && r.ScopeId == _offeringId))).ShouldBe(0);
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.UserId == tessId && r.ScopeType == ScopeType.Course))).ShouldBe(1);
        // 404 and 403 are both logged as access.denied.
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.AccessDenied))).ShouldBeGreaterThanOrEqualTo(4);
    }

    [DbFact]
    public async Task A_ta_of_the_offering_is_403_on_the_staff_routes_and_cannot_hand_out_roles()
    {
        var tessId = await NewStaffCandidateAsync("tess@example.edu");
        await AssignAsync(tessId, "TA");
        using var tess = NewClient();
        (await tess.LoginAsync("tess@example.edu", TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        using var list = await tess.GetAsync($"/api/offerings/{_offeringId}/staff");
        using var assign = await tess.PostAsync($"/api/offerings/{_offeringId}/staff", new { userId = tessId, role = "Lecturer" });

        list.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        assign.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    // ---------- staff directory ----------

    [DbFact]
    public async Task The_directory_lists_only_active_people_with_a_marker_and_never_email_or_system_admins()
    {
        var tess = await NewStaffCandidateAsync("tess@example.edu", RoleNames.TA, "Tess Assistant");
        var leo = await NewStaffCandidateAsync("leo@example.edu", RoleNames.Lecturer, "Leo Lecturer");
        await NewStaffCandidateAsync("gone@example.edu", RoleNames.TA, "Gone Person", active: false);
        await NewStaffCandidateAsync("student@example.edu", RoleNames.Student, "Stu Dent");
        await TestAccounts.CreateAsync(Factory, "root@example.edu", TestAccounts.StrongPassword, "Root Admin", true, RoleNames.TA, RoleNames.SystemAdmin);
        await TestAccounts.CreateAsync(Factory, "sa@example.edu", TestAccounts.StrongPassword, "Sally Admin", true, RoleNames.Lecturer, RoleNames.StudentsAdmin);

        using var all = await _director.GetAsync("/api/staff-directory");
        using var tas = await _director.GetAsync("/api/staff-directory?role=TA");
        using var lecturers = await _director.GetAsync("/api/staff-directory?role=Lecturer");

        all.StatusCode.ShouldBe(HttpStatusCode.OK);
        var text = await all.Content.ReadAsStringAsync();
        text.ShouldNotContain("@");
        text.ToLowerInvariant().ShouldNotContain("email");
        var allBody = JsonDocument.Parse(text).RootElement;
        allBody.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).Order().ShouldBe(new[] { tess, leo }.Order());
        allBody.GetProperty("items")[0].EnumerateObject().Select(p => p.Name).Order().ShouldBe(["fullName", "id", "universityId"]);
        (await BodyAsync(tas)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ShouldBe([tess]);
        (await BodyAsync(lecturers)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ShouldBe([leo]);
    }

    [DbFact]
    public async Task The_directory_searches_name_and_university_id_but_not_email_and_treats_wildcards_literally()
    {
        await NewStaffCandidateAsync("tess@example.edu", RoleNames.TA, "Tess Assistant");
        await NewStaffCandidateAsync("hidden@example.edu", RoleNames.TA, "Percent 100% Person");

        async Task<int> CountAsync(string q)
        {
            using var response = await _director.GetAsync($"/api/staff-directory?q={Uri.EscapeDataString(q)}");
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            return (await BodyAsync(response)).GetProperty("totalCount").GetInt32();
        }

        (await CountAsync("tess")).ShouldBe(1); // name, any letter case
        (await CountAsync("hidden@example")).ShouldBe(0); // email is not searchable
        (await CountAsync("100%")).ShouldBe(1);
        (await CountAsync("%")).ShouldBe(1); // a literal percent sign, not "match everything"
        (await CountAsync("_")).ShouldBe(0);
    }

    [DbFact]
    public async Task The_directory_rejects_an_unknown_role_and_a_bad_page_size_with_400()
    {
        foreach (var url in new[]
                 {
                     "/api/staff-directory?role=CourseDirector", "/api/staff-directory?role=Student", "/api/staff-directory?role=ta",
                     "/api/staff-directory?pageSize=101", "/api/staff-directory?pageSize=0", "/api/staff-directory?page=0",
                 })
        {
            using var response = await _director.GetAsync(url);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, url);
        }
    }
}
