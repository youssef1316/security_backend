using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Tests.Features.Auth;

public sealed class MeServiceTests
{
    private readonly IAccountGateway _accounts = Substitute.For<IAccountGateway>();
    private readonly ISessionGateway _sessions = Substitute.For<ISessionGateway>();
    private readonly IAuditLogger _audit = Substitute.For<IAuditLogger>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly MeService _me;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _sessionId = Guid.NewGuid();

    public MeServiceTests()
    {
        _me = new MeService(_accounts, _sessions, _audit, _currentUser);
        _currentUser.UserId.Returns(_userId);
        _currentUser.SessionId.Returns(_sessionId);
    }

    [Fact]
    public async Task Me_carries_the_profile_department_for_the_client_to_show()
    {
        var department = Guid.NewGuid();
        _accounts.FindByIdAsync(_userId, Arg.Any<CancellationToken>())
            .Returns(new AccountInfo(_userId, "d@example.edu", "D", true, false, department, "Computer Science"));
        _accounts.GetRoleAssignmentsAsync(_userId, Arg.Any<CancellationToken>()).Returns([]);

        var result = await _me.GetMeAsync(CancellationToken.None);

        result.Value!.DepartmentId.ShouldBe(department);
        result.Value.DepartmentName.ShouldBe("Computer Science");
    }

    [Fact]
    public async Task Me_has_no_department_fields_when_the_profile_has_none()
    {
        _accounts.FindByIdAsync(_userId, Arg.Any<CancellationToken>()).Returns(new AccountInfo(_userId, "a@example.edu", "A", true));
        _accounts.GetRoleAssignmentsAsync(_userId, Arg.Any<CancellationToken>()).Returns([]);

        var result = await _me.GetMeAsync(CancellationToken.None);

        result.Value!.DepartmentId.ShouldBeNull();
        result.Value.DepartmentName.ShouldBeNull();
    }

    [Fact]
    public async Task Changing_the_password_revokes_the_other_sessions_refreshes_this_one_and_audits()
    {
        _accounts.ChangePasswordAsync(_userId, "old", "new", Arg.Any<CancellationToken>()).Returns(Result.Ok());
        _sessions.RevokeAllExceptAsync(_userId, _sessionId, Arg.Any<CancellationToken>()).Returns(2);

        var result = await _me.ChangePasswordAsync(new ChangePasswordRequest("old", "new"), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        await _sessions.Received(1).RevokeAllExceptAsync(_userId, _sessionId, Arg.Any<CancellationToken>());
        await _sessions.Received(1).RefreshSignInAsync(_userId, Arg.Any<CancellationToken>());
        await _audit.Received(1).WriteNowAsync(Arg.Is<AuditEntry>(e => e.Action == AuditActions.PasswordChange), Arg.Any<CancellationToken>());
        await _audit.Received(1).WriteNowAsync(Arg.Is<AuditEntry>(e => e.Action == AuditActions.SessionRevoke), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_failed_password_change_touches_no_session_and_writes_no_audit()
    {
        var error = Errors.Validation("auth.password_change_failed", "no");
        _accounts.ChangePasswordAsync(_userId, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Result.Fail(error));

        var result = await _me.ChangePasswordAsync(new ChangePasswordRequest("old", "new"), CancellationToken.None);

        result.Error.ShouldBe(error);
        await _sessions.DidNotReceiveWithAnyArgs().RevokeAllExceptAsync(default, default, default);
        await _sessions.DidNotReceiveWithAnyArgs().RefreshSignInAsync(default, default);
        await _audit.DidNotReceiveWithAnyArgs().WriteNowAsync(default!, default);
    }

    [Fact]
    public async Task Revoking_an_unknown_or_foreign_session_is_not_found_and_not_audited()
    {
        _sessions.RevokeAsync(_userId, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(false);

        var result = await _me.RevokeSessionAsync(Guid.NewGuid(), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.NotFound);
        await _audit.DidNotReceiveWithAnyArgs().WriteNowAsync(default!, default);
    }

    [Fact]
    public async Task Revoking_an_own_session_is_audited_with_its_id()
    {
        var other = Guid.NewGuid();
        _sessions.RevokeAsync(_userId, other, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _me.RevokeSessionAsync(other, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        await _audit.Received(1).WriteNowAsync(
            Arg.Is<AuditEntry>(e => e.Action == AuditActions.SessionRevoke && e.EntityId == other.ToString()), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Everything_here_requires_a_signed_in_user()
    {
        _currentUser.UserId.Returns((Guid?)null);

        (await _me.GetMeAsync(CancellationToken.None)).Error!.Kind.ShouldBe(ErrorKind.Unauthorized);
        (await _me.ListSessionsAsync(CancellationToken.None)).Error!.Kind.ShouldBe(ErrorKind.Unauthorized);
        (await _me.RevokeSessionAsync(Guid.NewGuid(), CancellationToken.None)).Error!.Kind.ShouldBe(ErrorKind.Unauthorized);
        (await _me.ChangePasswordAsync(new ChangePasswordRequest("a", "b"), CancellationToken.None)).Error!.Kind.ShouldBe(ErrorKind.Unauthorized);
    }

    [Fact]
    public async Task Me_reports_whether_the_password_must_be_changed()
    {
        _accounts.FindByIdAsync(_userId, Arg.Any<CancellationToken>()).Returns(new AccountInfo(_userId, "a@example.edu", "A", true, MustChangePassword: true));
        _accounts.GetRoleAssignmentsAsync(_userId, Arg.Any<CancellationToken>()).Returns([]);

        var result = await _me.GetMeAsync(CancellationToken.None);

        result.Value!.MustChangePassword.ShouldBeTrue();
    }

    [Fact]
    public async Task Me_for_a_deactivated_account_is_unauthorized()
    {
        _accounts.FindByIdAsync(_userId, Arg.Any<CancellationToken>()).Returns(new AccountInfo(_userId, "a@example.edu", "A", false));

        (await _me.GetMeAsync(CancellationToken.None)).Error!.Kind.ShouldBe(ErrorKind.Unauthorized);
    }
}
