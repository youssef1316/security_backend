using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Admin;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Tests.Features.Admin;

/// <summary>The S6 rules at service level with fake ports (the HTTP behaviour is covered by the integration tests).</summary>
public sealed class AdminServiceTests
{
    private readonly IAdminAccountGateway _accounts = Substitute.For<IAdminAccountGateway>();
    private readonly ISessionGateway _sessions = Substitute.For<ISessionGateway>();
    private readonly IAuditLogger _audit = Substitute.For<IAuditLogger>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IClock _clock = Substitute.For<IClock>();
    private readonly Guid _actor = Guid.NewGuid();
    private readonly Guid _target = Guid.NewGuid();
    private readonly AdminRoleService _roles;
    private readonly AdminUserService _users;

    public AdminServiceTests()
    {
        _currentUser.UserId.Returns(_actor);
        _clock.UtcNow.Returns(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        _unitOfWork.BeginTransactionAsync(Arg.Any<CancellationToken>()).Returns(Substitute.For<IUnitOfWorkTransaction>());
        _accounts.FindAsync(_target, Arg.Any<CancellationToken>())
            .Returns(new AdminAccountState(_target, "t@example.edu", "Target Person", null, null, true));
        _roles = new AdminRoleService(_accounts, Substitute.For<IOfferingHandoverGateway>(), _sessions, _audit, _unitOfWork, _currentUser, _clock);
        _users = new AdminUserService(_accounts, _sessions, _audit, _unitOfWork, _currentUser, _clock);
    }

    [Theory]
    [InlineData(RoleNames.TA)]
    [InlineData(RoleNames.Lecturer)]
    [InlineData(RoleNames.Student)]
    [InlineData("Wizard")]
    [InlineData("")]
    public async Task Assign_refuses_every_role_outside_course_director_students_admin_and_system_admin(string role)
    {
        var result = await _roles.AssignAsync(_target, new AssignRoleRequest(role), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Validation);
        result.Error.Code.ShouldBe("role.not_assignable");
        await _accounts.DidNotReceiveWithAnyArgs().AssignGlobalRoleAsync(default, default!, default, default);
        _audit.DidNotReceiveWithAnyArgs().Add(default!);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Theory]
    [InlineData(RoleNames.TA)]
    [InlineData(RoleNames.Student)]
    public async Task Revoke_refuses_roles_that_cannot_be_managed_here(string role)
    {
        var result = await _roles.RevokeAsync(_target, role, CancellationToken.None);

        result.Error!.Code.ShouldBe("role.not_assignable");
        await _accounts.DidNotReceiveWithAnyArgs().RevokeGlobalRoleAsync(default, default!, default);
    }

    [Fact]
    public async Task Revoking_the_last_active_system_admin_is_a_conflict_and_changes_nothing()
    {
        _accounts.HoldsGlobalRoleAsync(_target, RoleNames.SystemAdmin, Arg.Any<CancellationToken>()).Returns(true);
        _accounts.CountActiveSystemAdminsAsync(_target, Arg.Any<CancellationToken>()).Returns(0);

        var result = await _roles.RevokeAsync(_target, RoleNames.SystemAdmin, CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Conflict);
        result.Error.Code.ShouldBe("role.last_system_admin");
        await _accounts.Received(1).LockSystemAdminChangesAsync(Arg.Any<CancellationToken>());
        await _accounts.DidNotReceiveWithAnyArgs().RevokeGlobalRoleAsync(default, default!, default);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Fact]
    public async Task Revoking_a_system_admin_role_while_another_active_admin_exists_saves_audits_and_ends_the_sessions()
    {
        _accounts.HoldsGlobalRoleAsync(_target, RoleNames.SystemAdmin, Arg.Any<CancellationToken>()).Returns(true);
        _accounts.CountActiveSystemAdminsAsync(_target, Arg.Any<CancellationToken>()).Returns(1);
        _accounts.RevokeGlobalRoleAsync(_target, RoleNames.SystemAdmin, Arg.Any<CancellationToken>()).Returns(true);
        _sessions.RevokeAllExceptAsync(_target, null, Arg.Any<CancellationToken>()).Returns(2);

        var result = await _roles.RevokeAsync(_target, RoleNames.SystemAdmin, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.RoleRevoke && e.UserId == _actor));
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.SessionRevoke));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Deactivating_the_last_active_system_admin_is_a_conflict()
    {
        _accounts.HoldsGlobalRoleAsync(_target, RoleNames.SystemAdmin, Arg.Any<CancellationToken>()).Returns(true);
        _accounts.CountActiveSystemAdminsAsync(_target, Arg.Any<CancellationToken>()).Returns(0);

        var result = await _users.UpdateAsync(_target, new UpdateUserRequest(null, null, null, false), CancellationToken.None);

        result.Error!.Code.ShouldBe("user.last_system_admin");
        await _accounts.DidNotReceiveWithAnyArgs().SetActiveAsync(default, default, default);
        await _sessions.DidNotReceiveWithAnyArgs().RevokeAllExceptAsync(default, default, default);
    }

    [Fact]
    public async Task Deactivating_a_user_revokes_all_sessions_and_audits_in_one_save()
    {
        _sessions.RevokeAllExceptAsync(_target, null, Arg.Any<CancellationToken>()).Returns(3);
        _accounts.GetAsync(_target, Arg.Any<CancellationToken>()).Returns(
            new AdminUserDto(_target, "t@example.edu", "Target Person", null, null, false, true, false, DateTimeOffset.UnixEpoch, []));

        var result = await _users.UpdateAsync(_target, new UpdateUserRequest(null, null, null, false), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        await _accounts.Received(1).SetActiveAsync(_target, false, Arg.Any<CancellationToken>());
        await _sessions.Received(1).RevokeAllExceptAsync(_target, null, Arg.Any<CancellationToken>());
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.UserDeactivate));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    private const string TemporaryPassword = "Tx9#kPqm4Zr&Wn2v";

    [Fact]
    public async Task Creating_an_account_returns_the_temporary_password_once_and_never_puts_it_into_the_audit_entry()
    {
        var newId = Guid.NewGuid();
        var expected = _clock.UtcNow + TemporaryPasswordPolicy.Lifetime;
        _accounts.CreateAsync(Arg.Any<NewAccount>(), _actor, expected, Arg.Any<CancellationToken>())
            .Returns(Result<CreatedAccount>.Ok(new CreatedAccount(newId, TemporaryPassword)));
        _accounts.GetAsync(newId, Arg.Any<CancellationToken>()).Returns(
            new AdminUserDto(newId, "n@example.edu", "New Person", null, null, true, true, false, DateTimeOffset.UnixEpoch, []));

        var result = await _users.CreateAsync(new CreateUserRequest("n@example.edu", "New Person", null, null, "Student"), CancellationToken.None);

        result.Value!.TemporaryPassword.ShouldBe(TemporaryPassword);
        result.Value.TemporaryPasswordExpiresAt.ShouldBe(expected);
        result.Value.ToString().ShouldNotContain(TemporaryPassword);
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e =>
            e.Action == AuditActions.UserCreate
            && e.NewValues != null
            && !e.NewValues.Values.Any(v => v != null && v.ToString()!.Contains(TemporaryPassword, StringComparison.Ordinal))));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_failed_create_saves_nothing()
    {
        _accounts.CreateAsync(Arg.Any<NewAccount>(), _actor, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Result<CreatedAccount>.Fail(Errors.Conflict("user.email_taken")));

        var result = await _users.CreateAsync(new CreateUserRequest("n@example.edu", "New Person", null, null, null), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Conflict);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Fact]
    public async Task Resetting_a_password_issues_a_new_one_revokes_all_sessions_and_audits_without_the_value()
    {
        var expected = _clock.UtcNow + TemporaryPasswordPolicy.Lifetime;
        _accounts.SetTemporaryPasswordAsync(_target, expected, Arg.Any<CancellationToken>()).Returns(TemporaryPassword);
        _sessions.RevokeAllExceptAsync(_target, null, Arg.Any<CancellationToken>()).Returns(2);

        var result = await _users.ResetTemporaryPasswordAsync(_target, CancellationToken.None);

        result.Value!.TemporaryPassword.ShouldBe(TemporaryPassword);
        result.Value.TemporaryPasswordExpiresAt.ShouldBe(expected);
        result.Value.ToString().ShouldNotContain(TemporaryPassword);
        await _sessions.Received(1).RevokeAllExceptAsync(_target, null, Arg.Any<CancellationToken>());
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e =>
            e.Action == AuditActions.UserPasswordReset
            && e.UserId == _actor
            && e.EntityId == _target.ToString()
            && e.NewValues != null
            && !e.NewValues.Values.Any(v => v != null && v.ToString()!.Contains(TemporaryPassword, StringComparison.Ordinal))));
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.SessionRevoke));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Resetting_your_own_password_is_a_conflict_and_changes_nothing()
    {
        var result = await _users.ResetTemporaryPasswordAsync(_actor, CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Conflict);
        result.Error.Code.ShouldBe("user.self_reset");
        await _accounts.DidNotReceiveWithAnyArgs().SetTemporaryPasswordAsync(default, default, default);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Fact]
    public async Task Resetting_an_unknown_or_deactivated_account_is_404_or_409_and_changes_nothing()
    {
        var unknown = Guid.NewGuid();
        var off = Guid.NewGuid();
        _accounts.FindAsync(unknown, Arg.Any<CancellationToken>()).Returns((AdminAccountState?)null);
        _accounts.FindAsync(off, Arg.Any<CancellationToken>()).Returns(new AdminAccountState(off, "o@example.edu", "Off Person", null, null, false));

        (await _users.ResetTemporaryPasswordAsync(unknown, CancellationToken.None)).Error!.Kind.ShouldBe(ErrorKind.NotFound);
        var inactive = await _users.ResetTemporaryPasswordAsync(off, CancellationToken.None);

        inactive.Error!.Kind.ShouldBe(ErrorKind.Conflict);
        inactive.Error.Code.ShouldBe("user.inactive");
        await _accounts.DidNotReceiveWithAnyArgs().SetTemporaryPasswordAsync(default, default, default);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }
}
