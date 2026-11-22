using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Admin;

/// <summary>POST /api/admin/users/{id}/temporary-password (D63). Role / CSRF / 404 coverage is also in AdminAccessTests.</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class AdminResetPasswordTests(TestDatabaseFixture database) : AdminTestBase(database)
{
    private const string TargetEmail = "target.user@example.edu";

    private static string Url(Guid id) => $"/api/admin/users/{id}/temporary-password";

    [DbFact]
    public async Task A_reset_returns_a_new_password_once_ends_the_sessions_and_forces_a_change()
    {
        var (admin, adminId) = await NewAdminAsync();
        using var _ = admin;
        var targetId = await TestAccounts.CreateAsync(Factory, TargetEmail, TestAccounts.StrongPassword, "Terry Target", true, RoleNames.Student);
        using var laptop = NewClient();
        using var phone = NewClient();
        (await laptop.LoginAsync(TargetEmail, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        (await phone.LoginAsync(TargetEmail, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
        var stampBefore = (await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == targetId))).SecurityStamp;

        using var response = await admin.PostAsync(Url(targetId));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await ApiClient.ReadAsync(response);
        body.EnumerateObject().Select(p => p.Name).Order().ShouldBe(["temporaryPassword", "temporaryPasswordExpiresAt", "userId"]);
        body.GetProperty("userId").GetGuid().ShouldBe(targetId);
        var password = body.GetProperty("temporaryPassword").GetString()!;
        password.Length.ShouldBe(16);
        body.GetProperty("temporaryPasswordExpiresAt").GetDateTimeOffset()
            .ShouldBeInRange(Factory.Clock.UtcNow.AddHours(71), Factory.Clock.UtcNow.AddHours(73));

        // Stored flags, new stamp, every session of the target is revoked (their old cookies are dead).
        var row = await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == targetId));
        row.MustChangePassword.ShouldBeTrue();
        row.TempPasswordExpiresAt.ShouldNotBeNull();
        row.SecurityStamp.ShouldNotBe(stampBefore);
        row.PasswordHash!.ShouldNotContain(password);
        (await laptop.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await phone.GetAsync("/api/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await QueryAsync(db => db.UserSessions.CountAsync(s => s.UserId == targetId && s.RevokedAt == null))).ShouldBe(0);
        (await QueryAsync(db => db.UserSessions.CountAsync(s => s.UserId == adminId && s.RevokedAt == null))).ShouldBe(1); // the admin's own session is untouched

        // The old password is dead; the new one logs in and must be changed.
        using var old = NewClient();
        (await old.LoginAsync(TargetEmail, TestAccounts.StrongPassword)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        using var fresh = NewClient();
        using var login = await fresh.LoginAsync(TargetEmail, password);
        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ApiClient.ReadAsync(login)).GetProperty("user").GetProperty("mustChangePassword").GetBoolean().ShouldBeTrue();
        (await fresh.GetAsync("/api/me/sessions")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [DbFact]
    public async Task A_reset_is_audited_without_the_password_and_the_reset_password_expires_after_72_hours()
    {
        var (admin, adminId) = await NewAdminAsync();
        using var _ = admin;
        var targetId = await TestAccounts.CreateAsync(Factory, TargetEmail, TestAccounts.StrongPassword, "Terry Target", true, RoleNames.Student);
        using var session = NewClient();
        (await session.LoginAsync(TargetEmail, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        using var response = await admin.PostAsync(Url(targetId));
        var password = (await ApiClient.ReadAsync(response)).GetProperty("temporaryPassword").GetString()!;

        var reset = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.UserPasswordReset));
        reset.UserId.ShouldBe(adminId);
        reset.EntityType.ShouldBe("user");
        reset.EntityId.ShouldBe(targetId.ToString());
        JsonDocument.Parse(reset.NewValues!).RootElement.GetProperty("mustChange").GetBoolean().ShouldBeTrue();
        var revoke = await QueryAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == AuditActions.SessionRevoke));
        JsonDocument.Parse(revoke.NewValues!).RootElement.GetProperty("reason").GetString().ShouldBe("password_reset");
        var everything = string.Join('\n', (await QueryAsync(db => db.AuditLogs.AsNoTracking().ToListAsync())).Select(a => a.NewValues + " " + a.OldValues));
        everything.ShouldNotContain(password);
        Factory.Logs.Everything().ShouldNotContain(password);

        Factory.Clock.Advance(TimeSpan.FromHours(73));
        using var late = NewClient();
        (await late.LoginAsync(TargetEmail, password)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [DbFact]
    public async Task A_reset_also_unlocks_a_locked_out_account()
    {
        using var admin = (await NewAdminAsync()).Client;
        var targetId = await TestAccounts.CreateAsync(Factory, TargetEmail, TestAccounts.StrongPassword, "Terry Target", true, RoleNames.Student);
        using var attacker = NewClient();
        for (var i = 0; i < 5; i++)
        {
            await attacker.LoginAsync(TargetEmail, "Not-The-Password-12!");
        }

        (await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == targetId))).LockoutEnd.ShouldNotBeNull();

        using var response = await admin.PostAsync(Url(targetId));
        var password = (await ApiClient.ReadAsync(response)).GetProperty("temporaryPassword").GetString()!;

        using var user = NewClient();
        (await user.LoginAsync(TargetEmail, password)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [DbFact]
    public async Task A_System_Admin_cannot_reset_their_own_password_that_way()
    {
        var (admin, adminId) = await NewAdminAsync();
        using var _ = admin;
        var hash = (await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == adminId))).PasswordHash;

        using var response = await admin.PostAsync(Url(adminId));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ApiClient.ReadAsync(response)).GetProperty("code").GetString().ShouldBe("user.self_reset");
        var row = await QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == adminId));
        row.PasswordHash.ShouldBe(hash);
        row.MustChangePassword.ShouldBeFalse();
        (await admin.GetAsync("/api/admin/users")).StatusCode.ShouldBe(HttpStatusCode.OK); // still signed in
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.UserPasswordReset))).ShouldBe(0);
    }

    [DbFact]
    public async Task Unknown_deactivated_and_deleted_accounts_are_404_or_409_and_change_nothing()
    {
        using var admin = (await NewAdminAsync()).Client;
        var offId = await TestAccounts.CreateAsync(Factory, "off@example.edu", TestAccounts.StrongPassword, "Off Person", active: false);
        var hash = (await QueryAsync(db => db.Users.AsNoTracking().IgnoreQueryFilters().SingleAsync(u => u.Id == offId))).PasswordHash;

        using var unknown = await admin.PostAsync(Url(Guid.NewGuid()));
        using var deactivated = await admin.PostAsync(Url(offId));

        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        deactivated.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ApiClient.ReadAsync(deactivated)).GetProperty("code").GetString().ShouldBe("user.inactive");
        var row = await QueryAsync(db => db.Users.AsNoTracking().IgnoreQueryFilters().SingleAsync(u => u.Id == offId));
        row.PasswordHash.ShouldBe(hash);
        row.MustChangePassword.ShouldBeFalse();
        (await QueryAsync(db => db.AuditLogs.CountAsync(a => a.Action == AuditActions.UserPasswordReset))).ShouldBe(0);
    }

    [DbFact]
    public async Task Another_System_Admin_can_reset_a_System_Admin_and_a_fresh_one_must_change_before_using_the_admin_routes()
    {
        var (admin, _) = await NewAdminAsync();
        using var first = admin;
        var (second, secondId) = await NewAdminAsync("second.admin@example.edu");
        using var secondClient = second;

        using var response = await first.PostAsync(Url(secondId));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var password = (await ApiClient.ReadAsync(response)).GetProperty("temporaryPassword").GetString()!;

        (await secondClient.GetAsync("/api/admin/users")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized); // sessions ended
        using var relogin = NewClient();
        (await relogin.LoginAsync("second.admin@example.edu", password)).EnsureSuccessStatusCode();
        using var gated = await relogin.GetAsync("/api/admin/users");
        gated.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await ApiClient.ReadAsync(gated)).GetProperty("code").GetString().ShouldBe("password.change_required");
        // A gated admin cannot reset anyone either.
        using var blockedReset = await relogin.PostAsync(Url(Guid.NewGuid()));
        blockedReset.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
