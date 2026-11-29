using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Admin;

/// <summary>GET / POST / PATCH /api/admin/users.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class AdminUsersTests(TestDatabaseFixture database) : AdminTestBase(database)
{
    // ---------- list ----------

    [DbFact]
    public async Task The_list_returns_a_page_and_never_leaks_sensitive_fields()
    {
        var (admin, adminId) = await NewAdminAsync();
        using var _ = admin;
        await TestAccounts.CreateAsync(Factory, "member@example.edu", TestAccounts.OtherStrongPassword, "Member One", true, RoleNames.Lecturer);

        using var response = await admin.GetAsync("/api/admin/users");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var text = await response.Content.ReadAsStringAsync();
        var json = JsonDocument.Parse(text).RootElement;
        json.GetProperty("totalCount").GetInt32().ShouldBe(2);
        json.GetProperty("page").GetInt32().ShouldBe(1);
        var items = json.GetProperty("items").EnumerateArray().ToList();
        items.Count.ShouldBe(2);

        // Exactly the documented fields, nothing more.
        foreach (var item in items)
        {
            item.EnumerateObject().Select(p => p.Name).Order().ShouldBe(
                ["createdAt", "departmentId", "email", "fullName", "id", "isActive", "isLockedOut", "mustChangePassword", "roles", "universityId"]);
        }

        var member = items.Single(i => i.GetProperty("email").GetString() == "member@example.edu");
        member.GetProperty("mustChangePassword").GetBoolean().ShouldBeFalse();
        member.GetProperty("roles")[0].GetProperty("role").GetString().ShouldBe("Lecturer");

        // The stored secrets of every user must not appear anywhere in the body.
        var users = await QueryAsync(db => db.Users.AsNoTracking().ToListAsync());
        foreach (var user in users)
        {
            user.PasswordHash.ShouldNotBeNullOrEmpty();
            text.ShouldNotContain(user.PasswordHash!);
            text.ShouldNotContain(user.SecurityStamp!);
            text.ShouldNotContain(user.ConcurrencyStamp!);
            text.ShouldNotContain(user.NormalizedEmail!, Case.Sensitive); // upper-case copy of the email
        }

        text.ShouldNotContain("passwordHash", Case.Insensitive);
        text.ShouldNotContain("securityStamp", Case.Insensitive);
        adminId.ShouldNotBe(Guid.Empty);
    }

    [DbFact]
    public async Task The_list_paginates_and_searches_and_treats_wildcards_literally()
    {
        using var admin = (await NewAdminAsync()).Client;
        foreach (var (email, name, uid) in new[]
                 {
                     ("a1@example.edu", "Ann_Lee", "U-1001"), ("a2@example.edu", "AnnXLee", "U-1002"),
                     ("a3@example.edu", "Bob Stone", "U-2003"), ("a4@example.edu", "Cara Moss", "U-2004"),
                 })
        {
            await CreateUserAsync(admin, email, name, "Student", uid);
        }

        var page2 = await ApiClient.ReadAsync(await admin.GetAsync("/api/admin/users?pageSize=2&page=2"));
        page2.GetProperty("totalCount").GetInt32().ShouldBe(5);
        page2.GetProperty("pageSize").GetInt32().ShouldBe(2);
        page2.GetProperty("items").GetArrayLength().ShouldBe(2);
        page2.GetProperty("totalPages").GetInt32().ShouldBe(3);

        async Task<List<string>> SearchAsync(string q) =>
            (await ApiClient.ReadAsync(await admin.GetAsync($"/api/admin/users?q={Uri.EscapeDataString(q)}")))
            .GetProperty("items").EnumerateArray().Select(i => i.GetProperty("email").GetString()!).Order().ToList();

        (await SearchAsync("bob")).ShouldBe(["a3@example.edu"]);                 // name, case-insensitive
        (await SearchAsync("a4@")).ShouldBe(["a4@example.edu"]);                 // email
        (await SearchAsync("U-200")).ShouldBe(["a3@example.edu", "a4@example.edu"]); // university id
        (await SearchAsync("n_L")).ShouldBe(["a1@example.edu"]);                 // "_" is not a wildcard
        (await SearchAsync("%")).ShouldBeEmpty();                                // nor is "%"
        (await SearchAsync("zzz-nobody")).ShouldBeEmpty();
    }

    [DbFact]
    public async Task Bad_list_parameters_are_400()
    {
        using var admin = (await NewAdminAsync()).Client;

        foreach (var url in new[]
                 {
                     "/api/admin/users?pageSize=101", "/api/admin/users?pageSize=0", "/api/admin/users?page=0",
                     "/api/admin/users?page=abc", $"/api/admin/users?q={new string('a', 101)}",
                 })
        {
            using var response = await admin.GetAsync(url);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, url);
        }
    }

    // ---------- create ----------

    [DbFact]
    public async Task Creating_an_account_gives_a_random_temporary_password_a_marker_role_and_must_change_flags()
    {
        var (admin, adminId) = await NewAdminAsync();
        using var _ = admin;

        var created = await CreateUserAsync(admin, "New.Person@Example.edu", "New Person", "Lecturer", "U-77");

        var password = created.GetProperty("temporaryPassword").GetString()!;
        password.Length.ShouldBe(16);
        password.ShouldContain(c => char.IsUpper(c));
        password.ShouldContain(c => char.IsLower(c));
        password.ShouldContain(c => char.IsDigit(c));
        password.ShouldContain(c => !char.IsLetterOrDigit(c));
        password.ShouldAllBe(c => !"0O1lIo".Contains(c, StringComparison.Ordinal)); // no look-alike characters
        created.GetProperty("temporaryPasswordExpiresAt").GetDateTimeOffset()
            .ShouldBeInRange(Factory.Clock.UtcNow.AddHours(71), Factory.Clock.UtcNow.AddHours(73));
        created.EnumerateObject().Select(p => p.Name).Order().ShouldBe(["temporaryPassword", "temporaryPasswordExpiresAt", "user"]);
        var user = created.GetProperty("user");
        user.GetProperty("isActive").GetBoolean().ShouldBeTrue();
        user.GetProperty("mustChangePassword").GetBoolean().ShouldBeTrue();
        user.GetProperty("universityId").GetString().ShouldBe("U-77");
        var role = user.GetProperty("roles").EnumerateArray().Single();
        role.GetProperty("role").GetString().ShouldBe("Lecturer");
        role.GetProperty("scopeType").GetString().ShouldBe("global");

        // Stored hashed only, flagged "must change", with the 72 h window; the marker role was assigned by the admin.
        var id = user.GetProperty("id").GetGuid();
        var row = await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id));
        row.PasswordHash.ShouldNotBeNullOrEmpty();
        row.PasswordHash.ShouldNotContain(password);
        row.MustChangePassword.ShouldBeTrue();
        row.TempPasswordExpiresAt!.Value.ShouldBe(created.GetProperty("temporaryPasswordExpiresAt").GetDateTimeOffset(), TimeSpan.FromMilliseconds(1));
        var marker = await QueryAsync(db => db.UserRoles.AsNoTracking().SingleAsync(r => r.UserId == id));
        marker.AssignedBy.ShouldBe(adminId);
        marker.ValidUntil.ShouldBeNull();

        // The new user can sign in with it (and is told to change it). Two accounts never share a password.
        using var newcomer = NewClient();
        using var login = await newcomer.LoginAsync("new.person@example.edu", password);
        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(login)).GetProperty("user").GetProperty("mustChangePassword").GetBoolean().ShouldBeTrue();
        var second = await CreateUserAsync(admin, "second.person@example.edu", "Second Person");
        second.GetProperty("temporaryPassword").GetString().ShouldNotBe(password);
    }

    [DbFact]
    public async Task Creating_an_account_writes_a_redacted_audit_row_and_the_temporary_password_is_never_stored_in_it()
    {
        var (admin, adminId) = await NewAdminAsync();
        using var _ = admin;
        var deptId = await SeedDepartmentAsync();

        using var response = await admin.PostAsync("/api/admin/users",
            new { email = "audited@example.edu", fullName = "Audited Person", role = "TA", departmentId = deptId });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = await ApiClient.ReadAsync(response);
        var id = IdOf(created);
        var code = created.GetProperty("temporaryPassword").GetString()!;

        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.UserCreate));
        audit.UserId.ShouldBe(adminId);
        audit.EntityType.ShouldBe("user");
        audit.EntityId.ShouldBe(id.ToString());
        audit.OldValues.ShouldBeNull();
        var values = JsonDocument.Parse(audit.NewValues!).RootElement;
        values.GetProperty("email").GetString().ShouldBe("audited@example.edu");
        values.GetProperty("globalRoles")[0].GetString().ShouldBe("TA");
        values.GetProperty("mustChange").GetBoolean().ShouldBeTrue();
        audit.CorrelationId.ShouldNotBeNullOrEmpty();

        // No audit row holds the temporary password or any hash/stamp.
        var rows = await QueryAsync(db => db.AuditLogs.AsNoTracking().ToListAsync());
        var everything = string.Join('\n', rows.Select(a => a.NewValues + " " + a.OldValues));
        everything.ShouldNotContain(code);
        everything.ShouldNotContain("hash", Case.Insensitive);
        everything.ShouldNotContain("stamp", Case.Insensitive);
        everything.ShouldNotContain("token", Case.Insensitive);
        everything.ShouldNotContain("password", Case.Insensitive);
        Factory.Logs.Everything().ShouldNotContain(code); // and the logs never hold it either
    }

    [DbFact]
    public async Task An_account_can_be_created_without_a_marker_role()
    {
        using var admin = (await NewAdminAsync()).Client;

        var created = await CreateUserAsync(admin, "plain@example.edu", "Plain Person", role: null);

        created.GetProperty("user").GetProperty("roles").GetArrayLength().ShouldBe(0);
    }

    [DbFact]
    public async Task Creating_with_bad_input_is_400_and_creates_nothing()
    {
        using var admin = (await NewAdminAsync()).Client;
        var before = await QueryAsync(db => db.Users.CountAsync());

        var bad = new object[]
        {
            new { email = "", fullName = "A B" },
            new { email = "not-an-email", fullName = "A B" },
            new { email = "a@example.edu", fullName = "" },
            new { email = "a@example.edu", fullName = new string('x', 201) },
            new { email = "a@example.edu", fullName = "Bell\u0007 Char" },
            new { email = "a@example.edu", fullName = "A B", universityId = "bad id!" },
            new { email = "a@example.edu", fullName = "A B", universityId = new string('9', 21) },
            new { email = "a@example.edu", fullName = "A B", departmentId = Guid.Empty },
            new { email = new string('a', 250) + "@example.edu", fullName = "A B" },
        };
        foreach (var body in bad)
        {
            using var response = await admin.PostAsync("/api/admin/users", body);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, JsonSerializer.Serialize(body));
            ProblemShape(await ApiClient.ReadAsync(response));
        }

        (await QueryAsync(db => db.Users.CountAsync())).ShouldBe(before);
    }

    [DbFact]
    public async Task Only_student_ta_lecturer_or_course_director_can_be_the_role_at_creation()
    {
        using var admin = (await NewAdminAsync()).Client;

        // CourseDirector is allowed since D106 (with a department, see AdminCreateDirectorTests); StudentsAdmin / SystemAdmin never.
        foreach (var role in new[] { "StudentsAdmin", "SystemAdmin", "Nobody", "student", "" })
        {
            using var response = await admin.PostAsync("/api/admin/users", new { email = "r@example.edu", fullName = "R R", role });
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, role);
            (await ApiClient.ReadAsync(response)).GetProperty("errors").TryGetProperty("role", out _).ShouldBeTrue(role);
        }

        (await QueryAsync(db => db.Users.CountAsync())).ShouldBe(1);
    }

    [DbFact]
    public async Task An_unknown_department_is_400_and_a_taken_email_or_university_id_is_409()
    {
        using var admin = (await NewAdminAsync()).Client;
        await CreateUserAsync(admin, "taken@example.edu", "First Person", "Student", "U-1");

        using var noDepartment = await admin.PostAsync("/api/admin/users",
            new { email = "d@example.edu", fullName = "D D", departmentId = Guid.NewGuid() });
        using var sameEmail = await admin.PostAsync("/api/admin/users", new { email = "TAKEN@example.edu", fullName = "Second Person" });
        using var sameUniversityId = await admin.PostAsync("/api/admin/users", new { email = "e@example.edu", fullName = "E E", universityId = "U-1" });

        noDepartment.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        sameEmail.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        sameUniversityId.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await QueryAsync(db => db.Users.CountAsync())).ShouldBe(2); // admin + the first account only
    }

    // ---------- patch: profile ----------

    [DbFact]
    public async Task Patch_changes_the_name_and_audits_only_the_changed_fields()
    {
        var (admin, adminId) = await NewAdminAsync();
        using var _ = admin;
        var id = IdOf(await CreateUserAsync(admin, "p@example.edu", "Old Name", "Student", "U-5"));

        using var response = await admin.SendAsync(Patch, $"/api/admin/users/{id}", new { fullName = "New Name" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(response)).GetProperty("fullName").GetString().ShouldBe("New Name");
        var audit = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.UserUpdate));
        audit.UserId.ShouldBe(adminId);
        audit.EntityId.ShouldBe(id.ToString());
        Fields(audit.OldValues).ShouldBe(new Dictionary<string, string> { ["fullName"] = "Old Name" });
        Fields(audit.NewValues).ShouldBe(new Dictionary<string, string> { ["fullName"] = "New Name" });
    }

    [DbFact]
    public async Task A_patch_that_changes_nothing_is_ok_and_writes_no_audit_row()
    {
        using var admin = (await NewAdminAsync()).Client;
        var id = IdOf(await CreateUserAsync(admin, "p@example.edu", "Same Name"));

        using var response = await admin.SendAsync(Patch, $"/api/admin/users/{id}", new { fullName = "Same Name", isActive = true });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.UserUpdate))).ShouldBe(0);
    }

    [DbFact]
    public async Task Bad_patch_bodies_are_400_and_a_university_id_of_someone_else_is_409()
    {
        using var admin = (await NewAdminAsync()).Client;
        await CreateUserAsync(admin, "one@example.edu", "One One", "Student", "U-1");
        var id = IdOf(await CreateUserAsync(admin, "two@example.edu", "Two Two", "Student", "U-2"));

        foreach (var body in new object[]
                 {
                     new { }, new { fullName = "" }, new { fullName = new string('x', 201) },
                     new { universityId = "bad id" }, new { departmentId = Guid.Empty },
                 })
        {
            using var response = await admin.SendAsync(Patch, $"/api/admin/users/{id}", body);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, JsonSerializer.Serialize(body));
        }

        using var unknownDepartment = await admin.SendAsync(Patch, $"/api/admin/users/{id}", new { departmentId = Guid.NewGuid() });
        using var taken = await admin.SendAsync(Patch, $"/api/admin/users/{id}", new { universityId = "U-1" });
        unknownDepartment.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        taken.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id))).UniversityId.ShouldBe("U-2");
    }

    // ---------- patch: deactivate / reactivate ----------

    [DbFact]
    public async Task Deactivating_ends_the_sessions_so_the_old_cookie_stops_working_and_login_fails_generically()
    {
        var (admin, adminId) = await NewAdminAsync();
        using var _ = admin;
        var (member, memberId) = await NewUserLoggedInAsync("member@example.edu", RoleNames.Student);
        using var memberClient = member;
        using var secondBrowser = memberClient.CloneWithSameCookies(Factory);
        (await memberClient.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var stampBefore = (await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == memberId))).SecurityStamp;

        using var response = await admin.SendAsync(Patch, $"/api/admin/users/{memberId}", new { isActive = false });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(response)).GetProperty("isActive").GetBoolean().ShouldBeFalse();

        // Existing cookies are dead immediately (rows revoked), on every browser holding them.
        (await memberClient.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await secondBrowser.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await QueryAsync(db => db.UserSessions.AsNoTracking().Where(s => s.UserId == memberId).ToListAsync()))
            .ShouldAllBe(s => s.RevokedAt != null);
        (await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == memberId))).SecurityStamp.ShouldNotBe(stampBefore);

        // Login fails with the same generic 401 as a wrong password, and leaves an "inactive" attempt row.
        using var fresh = NewClient();
        using var login = await fresh.LoginAsync("member@example.edu", TestAccounts.StrongPassword);
        login.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ApiClient.ReadAsync(login)).GetProperty("detail").GetString().ShouldBe("Invalid email or password.");

        // Audit: the deactivation (old/new isActive) and the session revoke.
        var deactivate = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.UserDeactivate));
        deactivate.UserId.ShouldBe(adminId);
        Fields(deactivate.OldValues).ShouldBe(new Dictionary<string, string> { ["isActive"] = "True" });
        Fields(deactivate.NewValues).ShouldBe(new Dictionary<string, string> { ["isActive"] = "False" });
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.SessionRevoke && a.EntityId == memberId.ToString()))).ShouldBe(1);
    }

    [DbFact]
    public async Task Reactivating_lets_the_user_log_in_again_with_the_same_password()
    {
        var (admin, _) = await NewAdminAsync();
        using var adminClient = admin;
        var memberId = await TestAccounts.CreateAsync(Factory, "member@example.edu", TestAccounts.StrongPassword, "Member One", true, RoleNames.Student);
        (await adminClient.SendAsync(Patch, $"/api/admin/users/{memberId}", new { isActive = false })).StatusCode.ShouldBe(HttpStatusCode.OK);
        using var blocked = NewClient();
        (await blocked.LoginAsync("member@example.edu", TestAccounts.StrongPassword)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        using var response = await adminClient.SendAsync(Patch, $"/api/admin/users/{memberId}", new { isActive = true });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var again = NewClient();
        (await again.LoginAsync("member@example.edu", TestAccounts.StrongPassword)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.UserReactivate))).ShouldBe(1);
    }

    [DbFact]
    public async Task The_last_active_system_admin_cannot_be_deactivated_but_a_spare_one_can()
    {
        var (admin, adminId) = await NewAdminAsync();
        using var adminClient = admin;
        var spare = await TestAccounts.CreateAsync(Factory, "spare@example.edu", null, "Spare Admin", true, RoleNames.SystemAdmin);

        // With a spare active admin around, the spare can be switched off; then the caller is the last active admin.
        using var spareOff = await adminClient.SendAsync(Patch, $"/api/admin/users/{spare}", new { isActive = false });
        using var selfOff = await adminClient.SendAsync(Patch, $"/api/admin/users/{adminId}", new { isActive = false });

        spareOff.StatusCode.ShouldBe(HttpStatusCode.OK);
        selfOff.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ApiClient.ReadAsync(selfOff)).GetProperty("code").GetString().ShouldBe("user.last_system_admin");
        (await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == adminId))).IsActive.ShouldBeTrue();
        (await adminClient.GetAsync("/api/admin/users")).StatusCode.ShouldBe(HttpStatusCode.OK); // still works
    }

    // jsonb is re-formatted by Postgres, so compare the parsed fields (name -> text) instead of the raw text.
    private static Dictionary<string, string> Fields(string? json) =>
        JsonDocument.Parse(json!).RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ToString());

    private static void ProblemShape(JsonElement problem)
    {
        problem.GetProperty("status").GetInt32().ShouldBe(400);
        problem.GetProperty("correlationId").GetString().ShouldNotBeNullOrEmpty();
        problem.TryGetProperty("exception", out _).ShouldBeFalse();
    }
}
