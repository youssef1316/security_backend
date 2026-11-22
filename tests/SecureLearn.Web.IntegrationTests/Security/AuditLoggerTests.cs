using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Security;

/// <summary>
/// The audit logger against the real database. The "business change" in these tests is a department row; adding a
/// second department with the same code makes the save fail (unique index), which stands in for any failing use case.
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class AuditLoggerTests(TestDatabaseFixture database) : AuthTestBase(database)
{
    private static AuditEntry Entry(string action = AuditActions.GradeUpdate, Guid? userId = null,
        IReadOnlyDictionary<string, object?>? newValues = null, IReadOnlyDictionary<string, object?>? oldValues = null) =>
        new(action, userId, "grade", "g-1", newValues, oldValues);

    private Department NewDepartment(string code = "CS") => Department.Create(code, "Computer Science", "Science", Factory.Clock.UtcNow);

    private Task<int> AuditCountAsync() => QueryAsync(db => db.AuditLogs.CountAsync());

    private async Task SeedDepartmentAsync(string code)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Departments.Add(NewDepartment(code));
        await db.SaveChangesAsync();
    }

    // ---------- Add: same SaveChanges / transaction ----------

    [DbFact]
    public async Task Add_commits_together_with_the_business_change()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();

        db.Departments.Add(NewDepartment());
        audit.Add(Entry());
        await db.SaveChangesAsync();

        (await AuditCountAsync()).ShouldBe(1);
        (await QueryAsync(c => c.Departments.CountAsync())).ShouldBe(1);
    }

    [DbFact]
    public async Task Add_alone_writes_nothing_until_the_unit_of_work_saves()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();

        audit.Add(Entry());

        (await AuditCountAsync()).ShouldBe(0);
    }

    [DbFact]
    public async Task When_the_business_change_fails_no_audit_row_is_written()
    {
        await SeedDepartmentAsync("CS");

        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();

        db.Departments.Add(NewDepartment("CS")); // duplicate code: the save will fail
        audit.Add(Entry());
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());

        (await AuditCountAsync()).ShouldBe(0);
        (await QueryAsync(c => c.Departments.CountAsync())).ShouldBe(1);
    }

    // ---------- WriteNowAsync: its own write ----------

    [DbFact]
    public async Task WriteNowAsync_persists_even_though_the_business_change_fails_afterwards()
    {
        await SeedDepartmentAsync("CS");

        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();

        db.Departments.Add(NewDepartment("CS")); // pending, doomed
        await audit.WriteNowAsync(Entry(AuditActions.AccessDenied), CancellationToken.None);
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync());

        var rows = await QueryAsync(c => c.AuditLogs.AsNoTracking().ToListAsync());
        rows.ShouldHaveSingleItem().Action.ShouldBe(AuditActions.AccessDenied);
    }

    [DbFact]
    public async Task WriteNowAsync_does_not_save_other_pending_changes_of_the_request()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();

        db.Departments.Add(NewDepartment("PENDING"));
        await audit.WriteNowAsync(Entry(AuditActions.LoginFailed), CancellationToken.None);

        (await AuditCountAsync()).ShouldBe(1);
        (await QueryAsync(c => c.Departments.CountAsync())).ShouldBe(0); // the department waits for its own save
    }

    [DbFact]
    public async Task A_row_queued_with_Add_is_not_written_twice_when_WriteNowAsync_is_also_used()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();

        audit.Add(Entry(AuditActions.GradeUpdate));
        await audit.WriteNowAsync(Entry(AuditActions.AccessDenied), CancellationToken.None);
        await db.SaveChangesAsync();

        var actions = (await QueryAsync(c => c.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync()));
        actions.Order().ShouldBe([AuditActions.AccessDenied, AuditActions.GradeUpdate]);
    }

    // ---------- what is stored ----------

    [DbFact]
    public async Task The_row_carries_the_action_entity_user_and_the_time_from_the_clock()
    {
        var userId = await TestAccounts.CreateAsync(Factory, "who@example.edu");
        await using var scope = Factory.Services.CreateAsyncScope();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();
        Factory.Clock.Advance(TimeSpan.FromHours(3));

        await audit.WriteNowAsync(Entry(AuditActions.GradePublish, userId), CancellationToken.None);

        var row = await QueryAsync(c => c.AuditLogs.AsNoTracking().SingleAsync());
        row.Action.ShouldBe(AuditActions.GradePublish);
        row.UserId.ShouldBe(userId);
        row.EntityType.ShouldBe("grade");
        row.EntityId.ShouldBe("g-1");
        row.OccurredAt.ShouldBe(Factory.Clock.UtcNow, TimeSpan.FromMilliseconds(1));
        row.IpAddress.ShouldBeNull(); // no HTTP request in this test
    }

    [DbFact]
    public async Task Passwords_hashes_tokens_and_stamps_never_reach_the_table()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();

        await audit.WriteNowAsync(Entry(AuditActions.PasswordChange, newValues: new Dictionary<string, object?>
        {
            ["password"] = "P@ssw0rd-super-secret-1",
            ["passwordHash"] = "AQAAAAEAACcQAAAAEJ-hash",
            ["activationToken"] = "tok-123-abc",
            ["securityStamp"] = "STAMP-XYZ",
            ["email"] = "visible@example.edu",
            ["nested"] = new { sessionCookie = "cookie-value", fine = "ok" },
        }), CancellationToken.None);

        var row = await QueryAsync(c => c.AuditLogs.AsNoTracking().SingleAsync());
        var text = row.NewValues!;
        foreach (var secret in new[] { "P@ssw0rd", "AQAAAAEAACcQ", "tok-123-abc", "STAMP-XYZ", "cookie-value", "passwordHash", "securityStamp" })
        {
            text.ShouldNotContain(secret);
        }

        var json = JsonDocument.Parse(text).RootElement;
        json.GetProperty("email").GetString().ShouldBe("visible@example.edu");
        json.GetProperty("nested").GetProperty("fine").GetString().ShouldBe("ok");
    }

    [DbFact]
    public async Task Only_the_changed_fields_are_stored_as_old_and_new_values()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();

        audit.Add(Entry(
            AuditActions.GradeUpdate,
            oldValues: new Dictionary<string, object?> { ["mark"] = 55.5m, ["feedback"] = "Good", ["status"] = "draft" },
            newValues: new Dictionary<string, object?> { ["mark"] = 62m, ["feedback"] = "Good", ["status"] = "draft" }));
        await db.SaveChangesAsync();

        var row = await QueryAsync(c => c.AuditLogs.AsNoTracking().SingleAsync());
        var oldValues = JsonDocument.Parse(row.OldValues!).RootElement;
        var newValues = JsonDocument.Parse(row.NewValues!).RootElement;
        oldValues.EnumerateObject().Select(p => p.Name).ShouldBe(["mark"]);
        newValues.EnumerateObject().Select(p => p.Name).ShouldBe(["mark"]);
        oldValues.GetProperty("mark").GetDecimal().ShouldBe(55.5m);
        newValues.GetProperty("mark").GetDecimal().ShouldBe(62m);
    }

    [DbFact]
    public async Task An_empty_action_is_rejected_by_the_domain_rule()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogger>();

        await Should.ThrowAsync<Domain.Exceptions.DomainException>(
            () => audit.WriteNowAsync(Entry(" "), CancellationToken.None));
        (await AuditCountAsync()).ShouldBe(0);
    }
}
