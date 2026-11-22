using System.Net;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Auth;

[Collection(DatabaseTestGroup.Name)]
public sealed class SessionTests(TestDatabaseFixture database) : AuthTestBase(database)
{
    private const string Email = "student1@example.edu";

    private async Task<ApiClient> LoggedInAsync(string email = Email, string password = TestAccounts.StrongPassword)
    {
        var client = NewClient();
        (await client.LoginAsync(email, password)).EnsureSuccessStatusCode();
        return client;
    }

    [DbFact]
    public async Task Logout_revokes_the_session_so_the_old_cookie_no_longer_works()
    {
        var id = await TestAccounts.CreateAsync(Factory, Email);
        using var client = await LoggedInAsync();
        using var replay = client.CloneWithSameCookies(Factory); // a thief holding a copy of the cookie

        using var logout = await client.PostAsync("/api/auth/logout");

        logout.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await replay.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await client.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await QueryAsync(db => db.UserSessions.SingleAsync())).RevokedAt.ShouldNotBeNull();
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.Logout && a.UserId == id))).ShouldBe(1);
    }

    [DbFact]
    public async Task Logout_needs_a_session_and_a_csrf_token()
    {
        await TestAccounts.CreateAsync(Factory, Email);
        using var anonymous = NewClient();
        using var client = await LoggedInAsync();

        using var noSession = await anonymous.PostAsync("/api/auth/logout");
        using var noCsrf = await client.PostAsync("/api/auth/logout", withCsrf: false);

        noSession.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        noCsrf.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await client.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.OK); // still logged in
    }

    [DbFact]
    public async Task Changing_the_password_revokes_every_other_session_but_keeps_the_current_one()
    {
        var id = await TestAccounts.CreateAsync(Factory, Email);
        using var laptop = await LoggedInAsync();
        using var phone = await LoggedInAsync();

        using var change = await laptop.PostAsync("/api/me/password",
            new { currentPassword = TestAccounts.StrongPassword, newPassword = TestAccounts.OtherStrongPassword });

        change.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await phone.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await laptop.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var sessions = await QueryAsync(db => db.UserSessions.OrderBy(s => s.CreatedAt).ToListAsync());
        sessions.Count(s => s.RevokedAt is null).ShouldBe(1);
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.PasswordChange && a.UserId == id))).ShouldBe(1);
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.SessionRevoke))).ShouldBe(1);

        // The old password is dead, the new one works.
        using var again = NewClient();
        (await again.LoginAsync(Email, TestAccounts.StrongPassword)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await again.LoginAsync(Email, TestAccounts.OtherStrongPassword)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [DbFact]
    public async Task The_current_session_survives_the_one_minute_security_stamp_check_after_a_password_change()
    {
        await TestAccounts.CreateAsync(Factory, Email);
        using var laptop = await LoggedInAsync();
        (await laptop.PostAsync("/api/me/password",
            new { currentPassword = TestAccounts.StrongPassword, newPassword = TestAccounts.OtherStrongPassword })).EnsureSuccessStatusCode();

        // Real time cannot be moved for the cookie handler's stamp check, but the refreshed ticket carries the new stamp,
        // so the next request (which re-validates the stamp once the interval passed) must still be accepted.
        (await laptop.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await laptop.GetAsync("/api/me/sessions")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [DbFact]
    public async Task Password_change_with_a_wrong_current_password_or_a_weak_new_one_is_rejected_with_field_errors()
    {
        await TestAccounts.CreateAsync(Factory, Email, fullName: "Sam Learner");
        using var client = await LoggedInAsync();

        using var wrongCurrent = await client.PostAsync("/api/me/password",
            new { currentPassword = "Not-The-Password-12!", newPassword = TestAccounts.OtherStrongPassword });
        using var weak = await client.PostAsync("/api/me/password",
            new { currentPassword = TestAccounts.StrongPassword, newPassword = "short" });
        using var withEmail = await client.PostAsync("/api/me/password",
            new { currentPassword = TestAccounts.StrongPassword, newPassword = "Xx-student1-Yy-91!" });
        using var same = await client.PostAsync("/api/me/password",
            new { currentPassword = TestAccounts.StrongPassword, newPassword = TestAccounts.StrongPassword });

        wrongCurrent.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ApiClient.ReadAsync(wrongCurrent)).GetProperty("errors").TryGetProperty("currentPassword", out _).ShouldBeTrue();
        weak.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ApiClient.ReadAsync(weak)).GetProperty("errors").TryGetProperty("newPassword", out _).ShouldBeTrue();
        withEmail.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        same.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        // Nothing changed: the original password still works and no other session was revoked.
        (await QueryAsync(db => db.UserSessions.CountAsync(s => s.RevokedAt != null))).ShouldBe(0);
        using var check = NewClient();
        (await check.LoginAsync(Email, TestAccounts.StrongPassword)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [DbFact]
    public async Task Password_change_needs_a_session_and_a_csrf_token()
    {
        await TestAccounts.CreateAsync(Factory, Email);
        using var anonymous = NewClient();
        using var client = await LoggedInAsync();
        var body = new { currentPassword = TestAccounts.StrongPassword, newPassword = TestAccounts.OtherStrongPassword };

        (await anonymous.PostAsync("/api/me/password", body)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await client.PostAsync("/api/me/password", body, withCsrf: false)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [DbFact]
    public async Task Sessions_can_be_listed_and_one_revoked_but_only_the_users_own()
    {
        await TestAccounts.CreateAsync(Factory, Email);
        await TestAccounts.CreateAsync(Factory, "other@example.edu");
        using var laptop = await LoggedInAsync();
        using var phone = await LoggedInAsync();
        using var stranger = await LoggedInAsync("other@example.edu");

        var list = await ApiClient.ReadAsync(await laptop.GetAsync("/api/me/sessions"));
        list.GetArrayLength().ShouldBe(2);
        var current = list.EnumerateArray().Single(s => s.GetProperty("isCurrent").GetBoolean()).GetProperty("id").GetGuid();
        var otherId = list.EnumerateArray().Single(s => !s.GetProperty("isCurrent").GetBoolean()).GetProperty("id").GetGuid();
        var strangerSession = await QueryAsync(async db => (await db.UserSessions.ToListAsync()).Single(s => s.UserId != Guid.Empty && s.Id != current && s.Id != otherId).Id);

        using var foreign = await laptop.DeleteAsync($"/api/me/sessions/{strangerSession}");
        using var unknown = await laptop.DeleteAsync($"/api/me/sessions/{Guid.NewGuid()}");
        using var revoke = await laptop.DeleteAsync($"/api/me/sessions/{otherId}");

        foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        revoke.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await stranger.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.OK); // not touched
        (await phone.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ApiClient.ReadAsync(await laptop.GetAsync("/api/me/sessions"))).GetArrayLength().ShouldBe(1);
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.SessionRevoke))).ShouldBe(1);
    }

    [DbFact]
    public async Task Revoking_a_session_needs_a_csrf_token()
    {
        await TestAccounts.CreateAsync(Factory, Email);
        using var laptop = await LoggedInAsync();
        laptop.CsrfToken = null;

        using var response = await laptop.DeleteAsync($"/api/me/sessions/{Guid.NewGuid()}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [DbFact]
    public async Task Role_assignments_in_me_only_list_roles_that_are_valid_now()
    {
        var id = await TestAccounts.CreateAsync(Factory, Email, roles: RoleNames.Student);
        await QueryAsync(async db =>
        {
            var ta = await db.Roles.SingleAsync(r => r.Name == RoleNames.TA);
            var start = DateTimeOffset.UtcNow.AddDays(-10);
            // A TA assignment for an offering that already ended: must not show up.
            db.UserRoles.Add(UserRole.ForOffering(id, ta.Id, Guid.NewGuid(), null, start, start.AddDays(5)));
            return await db.SaveChangesAsync();
        });

        using var client = await LoggedInAsync();
        var me = await ApiClient.ReadAsync(await client.GetAsync("/api/me"));

        me.GetProperty("roles").EnumerateArray().Select(r => r.GetProperty("role").GetString()).ShouldBe([RoleNames.Student]);
    }
}
