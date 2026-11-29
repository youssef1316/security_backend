using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Tests.Features.Auth;

public sealed class AuthServiceTests
{
    private readonly IAccountGateway _accounts = Substitute.For<IAccountGateway>();
    private readonly ISessionGateway _sessions = Substitute.For<ISessionGateway>();
    private readonly ILoginAttemptRecorder _attempts = Substitute.For<ILoginAttemptRecorder>();
    private readonly IAuditLogger _audit = Substitute.For<IAuditLogger>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly AuthService _service;

    private static readonly AccountInfo Active = new(Guid.NewGuid(), "sam@example.edu", "Sam", true);

    public AuthServiceTests()
    {
        _service = new AuthService(_accounts, _sessions, _attempts, _audit, _currentUser);
        _accounts.GetRoleAssignmentsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns([new RoleAssignmentDto(RoleNames.Student, "global", null)]);
    }

    [Fact]
    public async Task Correct_credentials_sign_in_record_a_success_and_audit_it()
    {
        _accounts.FindByEmailAsync("sam@example.edu", Arg.Any<CancellationToken>()).Returns(Active);
        _accounts.CheckPasswordAsync(Active.Id, "pw", Arg.Any<CancellationToken>()).Returns(PasswordCheck.Succeeded);

        var result = await _service.LoginAsync(new LoginRequest("  sam@example.edu ", "pw"), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value!.Id.ShouldBe(Active.Id);
        result.Value.Roles.Single().Role.ShouldBe(RoleNames.Student);
        await _sessions.Received(1).SignInAsync(Active.Id, Arg.Any<CancellationToken>());
        await _attempts.Received(1).RecordSuccessAsync("sam@example.edu", Arg.Any<CancellationToken>());
        await _audit.Received(1).WriteNowAsync(
            Arg.Is<AuditEntry>(e => e.Action == AuditActions.LoginSucceeded && e.UserId == Active.Id), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Login_returns_the_profile_department_loaded_by_id()
    {
        var departmentId = Guid.NewGuid();
        _accounts.FindByEmailAsync("sam@example.edu", Arg.Any<CancellationToken>()).Returns(Active);
        _accounts.CheckPasswordAsync(Active.Id, "pw", Arg.Any<CancellationToken>()).Returns(PasswordCheck.Succeeded);
        // Only FindByIdAsync fills the department (FindByEmailAsync does not).
        _accounts.FindByIdAsync(Active.Id, Arg.Any<CancellationToken>()).Returns(Active with { DepartmentId = departmentId, DepartmentName = "Computing" });

        var result = await _service.LoginAsync(new LoginRequest("sam@example.edu", "pw"), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value!.DepartmentId.ShouldBe(departmentId);
        result.Value.DepartmentName.ShouldBe("Computing");
        result.Value.Email.ShouldBe("sam@example.edu");
        result.Value.Roles.Single().Role.ShouldBe(RoleNames.Student);
    }

    [Fact]
    public async Task Login_of_an_account_without_a_department_returns_null_department_fields()
    {
        _accounts.FindByEmailAsync("sam@example.edu", Arg.Any<CancellationToken>()).Returns(Active);
        _accounts.CheckPasswordAsync(Active.Id, "pw", Arg.Any<CancellationToken>()).Returns(PasswordCheck.Succeeded);
        _accounts.FindByIdAsync(Active.Id, Arg.Any<CancellationToken>()).Returns(Active);

        var result = await _service.LoginAsync(new LoginRequest("sam@example.edu", "pw"), CancellationToken.None);

        result.Value!.DepartmentId.ShouldBeNull();
        result.Value.DepartmentName.ShouldBeNull();
    }

    [Fact]
    public async Task Unknown_user_burns_a_dummy_hash_records_the_attempt_and_returns_the_generic_error()
    {
        _accounts.FindByEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((AccountInfo?)null);

        var result = await _service.LoginAsync(new LoginRequest("ghost@example.edu", "pw"), CancellationToken.None);

        AssertGenericFailure(result);
        _accounts.Received(1).SimulatePasswordCheck("pw");
        await _attempts.Received(1).RecordFailureAsync("ghost@example.edu", "unknown_user", Arg.Any<CancellationToken>());
        await _sessions.DidNotReceiveWithAnyArgs().SignInAsync(default, default);
        await _audit.Received(1).WriteNowAsync(
            Arg.Is<AuditEntry>(e => e.Action == AuditActions.LoginFailed && e.UserId == null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_right_but_expired_temporary_password_is_the_generic_failure_with_a_bad_password_attempt_and_a_precise_audit_reason()
    {
        _accounts.FindByEmailAsync("sam@example.edu", Arg.Any<CancellationToken>()).Returns(Active with { MustChangePassword = true });
        _accounts.CheckPasswordAsync(Active.Id, "pw", Arg.Any<CancellationToken>()).Returns(PasswordCheck.TemporaryPasswordExpired);

        var result = await _service.LoginAsync(new LoginRequest("sam@example.edu", "pw"), CancellationToken.None);

        AssertGenericFailure(result);
        await _attempts.Received(1).RecordFailureAsync("sam@example.edu", "bad_password", Arg.Any<CancellationToken>());
        await _sessions.DidNotReceiveWithAnyArgs().SignInAsync(default, default);
        await _audit.Received(1).WriteNowAsync(
            Arg.Is<AuditEntry>(e => e.Action == AuditActions.LoginFailed && (string?)e.NewValues!["reason"] == "temp_password_expired"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Login_with_a_temporary_password_succeeds_and_says_the_password_must_be_changed()
    {
        var temporary = Active with { MustChangePassword = true };
        _accounts.FindByEmailAsync("sam@example.edu", Arg.Any<CancellationToken>()).Returns(temporary);
        _accounts.CheckPasswordAsync(Active.Id, "pw", Arg.Any<CancellationToken>()).Returns(PasswordCheck.Succeeded);

        var result = await _service.LoginAsync(new LoginRequest("sam@example.edu", "pw"), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value!.MustChangePassword.ShouldBeTrue();
    }

    [Theory]
    [InlineData(PasswordCheck.Failed, "bad_password")]
    [InlineData(PasswordCheck.LockedOut, "locked_out")]
    public async Task A_failed_password_check_gives_the_same_error_with_the_right_reason(PasswordCheck check, string reason)
    {
        _accounts.FindByEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Active);
        _accounts.CheckPasswordAsync(Active.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(check);

        var result = await _service.LoginAsync(new LoginRequest("sam@example.edu", "pw"), CancellationToken.None);

        AssertGenericFailure(result);
        await _attempts.Received(1).RecordFailureAsync("sam@example.edu", reason, Arg.Any<CancellationToken>());
        await _sessions.DidNotReceiveWithAnyArgs().SignInAsync(default, default);
    }

    [Fact]
    public async Task An_inactive_account_never_reaches_the_password_check_but_still_costs_a_hash()
    {
        _accounts.FindByEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Active with { IsActive = false });

        var result = await _service.LoginAsync(new LoginRequest("sam@example.edu", "pw"), CancellationToken.None);

        AssertGenericFailure(result);
        _accounts.Received(1).SimulatePasswordCheck("pw");
        await _accounts.DidNotReceiveWithAnyArgs().CheckPasswordAsync(default, default!, default);
        await _attempts.Received(1).RecordFailureAsync("sam@example.edu", "inactive", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task All_failure_kinds_return_the_identical_error()
    {
        var errors = new List<Error>();
        _accounts.FindByEmailAsync("none@example.edu", Arg.Any<CancellationToken>()).Returns((AccountInfo?)null);
        _accounts.FindByEmailAsync("off@example.edu", Arg.Any<CancellationToken>()).Returns(Active with { IsActive = false });
        _accounts.FindByEmailAsync("sam@example.edu", Arg.Any<CancellationToken>()).Returns(Active);
        _accounts.CheckPasswordAsync(Active.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(PasswordCheck.Failed);

        foreach (var email in new[] { "none@example.edu", "off@example.edu", "sam@example.edu" })
        {
            errors.Add((await _service.LoginAsync(new LoginRequest(email, "pw"), CancellationToken.None)).Error!);
        }

        errors.Distinct().Count().ShouldBe(1);
    }

    [Fact]
    public async Task The_failure_audit_never_carries_the_submitted_password()
    {
        _accounts.FindByEmailAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Active);
        _accounts.CheckPasswordAsync(Active.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(PasswordCheck.Failed);

        await _service.LoginAsync(new LoginRequest("sam@example.edu", "Very-Secret-Pw-1!"), CancellationToken.None);

        await _audit.Received().WriteNowAsync(
            Arg.Is<AuditEntry>(e => e.NewValues != null && !e.NewValues.Values.Contains("Very-Secret-Pw-1!")), Arg.Any<CancellationToken>());
        await _attempts.DidNotReceive().RecordFailureAsync(Arg.Is<string>(s => s.Contains("Very-Secret")), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Logout_signs_out_and_audits_for_the_current_user()
    {
        var id = Guid.NewGuid();
        _currentUser.UserId.Returns(id);

        var result = await _service.LogoutAsync(CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        await _sessions.Received(1).SignOutAsync(Arg.Any<CancellationToken>());
        await _audit.Received(1).WriteNowAsync(Arg.Is<AuditEntry>(e => e.Action == AuditActions.Logout && e.UserId == id), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Logout_without_a_user_is_unauthorized()
    {
        _currentUser.UserId.Returns((Guid?)null);

        var result = await _service.LogoutAsync(CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Unauthorized);
        await _sessions.DidNotReceiveWithAnyArgs().SignOutAsync(default);
    }

    private static void AssertGenericFailure(Result<MeDto> result)
    {
        result.IsSuccess.ShouldBeFalse();
        result.Error!.Kind.ShouldBe(ErrorKind.Unauthorized);
        result.Error.Code.ShouldBe(AuthService.GenericFailureCode);
        result.Error.Message.ShouldBe("Invalid email or password.");
    }
}
