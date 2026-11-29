using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Admin;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Application.Features.Enrolments;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Tests.Features.Admin;

/// <summary>The Students Admin's student-account use cases (D101) at service level with fake ports.</summary>
public sealed class StudentAccountServiceTests
{
    private const string TemporaryPassword = "Tx9#kPqm4Zr&Wn2v";

    private readonly IAdminAccountGateway _accounts = Substitute.For<IAdminAccountGateway>();
    private readonly ISessionGateway _sessions = Substitute.For<ISessionGateway>();
    private readonly IAuditLogger _audit = Substitute.For<IAuditLogger>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IClock _clock = Substitute.For<IClock>();
    private readonly IOfferingHandoverGateway _handover = Substitute.For<IOfferingHandoverGateway>();
    private readonly IAutoEnrolmentGateway _autoGateway = Substitute.For<IAutoEnrolmentGateway>();
    private readonly IEnrolmentGateway _enrolments = Substitute.For<IEnrolmentGateway>();
    private readonly Guid _actor = Guid.NewGuid();
    private readonly Guid _student = Guid.NewGuid();
    private readonly Guid _staff = Guid.NewGuid();
    private readonly AdminUserService _users;

    public StudentAccountServiceTests()
    {
        _currentUser.UserId.Returns(_actor);
        _clock.UtcNow.Returns(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        _unitOfWork.BeginTransactionAsync(Arg.Any<CancellationToken>()).Returns(Substitute.For<IUnitOfWorkTransaction>());

        // _student is a student account; _staff exists but is NOT one; the caller (a Students Admin) exists but is not one either.
        foreach (var id in new[] { _student, _staff, _actor })
        {
            _accounts.FindAsync(id, Arg.Any<CancellationToken>()).Returns(new AdminAccountState(id, "x@example.edu", "Some Person", null, null, true));
        }

        _accounts.IsStudentAccountAsync(_student, Arg.Any<CancellationToken>()).Returns(true);
        _users = new AdminUserService(
            _accounts, _sessions, _audit, _unitOfWork, _currentUser, _clock,
            new DirectorHandover(_accounts, _handover, _audit, _clock),
            new DepartmentAutoEnrolment(_autoGateway, _handover, _enrolments, _audit, _clock));
    }

    // ---------- create ----------

    [Fact]
    public async Task Creating_a_student_always_gives_the_global_student_marker_and_audits_as_the_caller()
    {
        var newId = Guid.NewGuid();
        var expected = _clock.UtcNow + TemporaryPasswordPolicy.Lifetime;
        _accounts.CreateAsync(Arg.Any<NewAccount>(), _actor, expected, Arg.Any<CancellationToken>())
            .Returns(Result<CreatedAccount>.Ok(new CreatedAccount(newId, TemporaryPassword)));
        _accounts.GetAsync(newId, Arg.Any<CancellationToken>()).Returns(
            new AdminUserDto(newId, "n@example.edu", "New Person", "U-1", null, true, true, false, DateTimeOffset.UnixEpoch, []));

        var result = await _users.CreateStudentAccountAsync(new CreateStudentAccountRequest(" n@example.edu ", " New Person ", "U-1", null), CancellationToken.None);

        result.Value!.TemporaryPassword.ShouldBe(TemporaryPassword);
        result.Value.TemporaryPasswordExpiresAt.ShouldBe(expected);
        result.Value.ToString().ShouldNotContain(TemporaryPassword);
        await _accounts.Received(1).CreateAsync(
            Arg.Is<NewAccount>(a => a.MarkerRole == RoleNames.Student && a.Email == "n@example.edu" && a.FullName == "New Person"),
            _actor, expected, Arg.Any<CancellationToken>());
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e =>
            e.Action == AuditActions.UserCreate
            && e.UserId == _actor
            && e.NewValues != null
            && ((string[])e.NewValues["globalRoles"]!).SequenceEqual(new[] { RoleNames.Student })
            && !e.NewValues.Values.Any(v => v != null && v.ToString()!.Contains(TemporaryPassword, StringComparison.Ordinal))));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_failed_student_create_saves_nothing()
    {
        _accounts.CreateAsync(Arg.Any<NewAccount>(), _actor, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Result<CreatedAccount>.Fail(Errors.Conflict("user.email_taken")));

        var result = await _users.CreateStudentAccountAsync(new CreateStudentAccountRequest("n@example.edu", "New Person", null, null), CancellationToken.None);

        result.Error!.Code.ShouldBe("user.email_taken");
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    // ---------- list ----------

    [Fact]
    public async Task The_student_list_asks_the_student_only_query_and_never_the_full_one()
    {
        _accounts.ListStudentAccountsAsync("ann", 2, 10, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<AdminUserDto>([], 2, 10, 0));

        var result = await _users.ListStudentAccountsAsync(new ListUsersQuery(" ann ", 2, 10), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        await _accounts.DidNotReceiveWithAnyArgs().ListAsync(default, default, default, default);
    }

    // ---------- update ----------

    [Fact]
    public async Task Updating_a_student_changes_the_profile_and_audits_in_one_save()
    {
        _accounts.UpdateProfileAsync(_student, "New Name", null, null, Arg.Any<CancellationToken>()).Returns(Result.Ok());
        _accounts.GetAsync(_student, Arg.Any<CancellationToken>()).Returns(
            new AdminUserDto(_student, "x@example.edu", "New Name", null, null, true, false, false, DateTimeOffset.UnixEpoch, []));

        var result = await _users.UpdateStudentAccountAsync(_student, new UpdateUserRequest("New Name", null, null, null), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.UserUpdate && e.UserId == _actor));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Deactivating_a_student_revokes_all_sessions_and_audits_in_one_save()
    {
        _sessions.RevokeAllExceptAsync(_student, null, Arg.Any<CancellationToken>()).Returns(2);
        _accounts.GetAsync(_student, Arg.Any<CancellationToken>()).Returns(
            new AdminUserDto(_student, "x@example.edu", "Some Person", null, null, false, false, false, DateTimeOffset.UnixEpoch, []));

        var result = await _users.UpdateStudentAccountAsync(_student, new UpdateUserRequest(null, null, null, false), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        await _accounts.Received(1).SetActiveAsync(_student, false, Arg.Any<CancellationToken>());
        await _sessions.Received(1).RevokeAllExceptAsync(_student, null, Arg.Any<CancellationToken>());
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.UserDeactivate && e.UserId == _actor));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    // ---------- the target must be a student account: one and the same 404 ----------

    [Fact]
    public async Task Every_write_on_a_staff_account_unknown_id_or_the_caller_is_the_same_404_and_changes_nothing()
    {
        var unknown = Guid.NewGuid();
        _accounts.FindAsync(unknown, Arg.Any<CancellationToken>()).Returns((AdminAccountState?)null);

        foreach (var target in new[] { _staff, unknown, _actor })
        {
            var results = new[]
            {
                (await _users.UpdateStudentAccountAsync(target, new UpdateUserRequest("X Y", null, null, false), CancellationToken.None)).Error,
                (await _users.ResetStudentTemporaryPasswordAsync(target, CancellationToken.None)).Error,
                (await _users.RevokeStudentSessionsAsync(target, CancellationToken.None)).Error,
            };

            foreach (var error in results)
            {
                error!.Kind.ShouldBe(ErrorKind.NotFound);
                error.Code.ShouldBe("student_account.not_found");
            }
        }

        await _accounts.DidNotReceiveWithAnyArgs().UpdateProfileAsync(default, default!, default, default, default);
        await _accounts.DidNotReceiveWithAnyArgs().SetActiveAsync(default, default, default);
        await _accounts.DidNotReceiveWithAnyArgs().SetTemporaryPasswordAsync(default, default, default);
        await _sessions.DidNotReceiveWithAnyArgs().RevokeAllExceptAsync(default, default, default);
        _audit.DidNotReceiveWithAnyArgs().Add(default!);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Fact]
    public async Task The_caller_is_refused_even_when_the_gateway_would_call_them_a_student()
    {
        _accounts.IsStudentAccountAsync(_actor, Arg.Any<CancellationToken>()).Returns(true);

        (await _users.UpdateStudentAccountAsync(_actor, new UpdateUserRequest(null, null, null, false), CancellationToken.None))
            .Error!.Code.ShouldBe("student_account.not_found");
        (await _users.ResetStudentTemporaryPasswordAsync(_actor, CancellationToken.None))
            .Error!.Code.ShouldBe("student_account.not_found");
        await _accounts.DidNotReceiveWithAnyArgs().SetActiveAsync(default, default, default);
    }

    // ---------- reset / revoke ----------

    [Fact]
    public async Task Resetting_a_student_password_issues_a_new_one_revokes_sessions_and_audits_without_the_value()
    {
        var expected = _clock.UtcNow + TemporaryPasswordPolicy.Lifetime;
        _accounts.SetTemporaryPasswordAsync(_student, expected, Arg.Any<CancellationToken>()).Returns(TemporaryPassword);
        _sessions.RevokeAllExceptAsync(_student, null, Arg.Any<CancellationToken>()).Returns(1);

        var result = await _users.ResetStudentTemporaryPasswordAsync(_student, CancellationToken.None);

        result.Value!.TemporaryPassword.ShouldBe(TemporaryPassword);
        result.Value.TemporaryPasswordExpiresAt.ShouldBe(expected);
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e =>
            e.Action == AuditActions.UserPasswordReset
            && e.UserId == _actor
            && e.NewValues != null
            && !e.NewValues.Values.Any(v => v != null && v.ToString()!.Contains(TemporaryPassword, StringComparison.Ordinal))));
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.SessionRevoke));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Resetting_a_deactivated_student_is_a_409_like_the_admin_route()
    {
        _accounts.FindAsync(_student, Arg.Any<CancellationToken>()).Returns(new AdminAccountState(_student, "x@example.edu", "Some Person", null, null, false));

        var result = await _users.ResetStudentTemporaryPasswordAsync(_student, CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Conflict);
        result.Error.Code.ShouldBe("user.inactive");
        await _accounts.DidNotReceiveWithAnyArgs().SetTemporaryPasswordAsync(default, default, default);
    }

    [Fact]
    public async Task Revoking_a_students_sessions_audits_the_count_as_the_caller()
    {
        _sessions.RevokeAllExceptAsync(_student, null, Arg.Any<CancellationToken>()).Returns(3);

        var result = await _users.RevokeStudentSessionsAsync(_student, CancellationToken.None);

        result.Value!.RevokedCount.ShouldBe(3);
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.SessionRevoke && e.UserId == _actor));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    // ---------- the System Admin routes keep their own behaviour ----------

    [Fact]
    public async Task The_system_admin_use_cases_do_not_apply_the_student_rule()
    {
        // _staff is not a student account, yet the System Admin may reset them, and an unknown id is still "user.not_found".
        _accounts.SetTemporaryPasswordAsync(_staff, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>()).Returns(TemporaryPassword);

        (await _users.ResetTemporaryPasswordAsync(_staff, CancellationToken.None)).IsSuccess.ShouldBeTrue();
        (await _users.ResetTemporaryPasswordAsync(Guid.NewGuid(), CancellationToken.None)).Error!.Code.ShouldBe("user.not_found");
        (await _users.ResetTemporaryPasswordAsync(_actor, CancellationToken.None)).Error!.Code.ShouldBe("user.self_reset");
        await _accounts.DidNotReceiveWithAnyArgs().IsStudentAccountAsync(default, default);
    }

    // ---------- validator ----------

    [Theory]
    [InlineData("a@example.edu", "Ann Lee", true)]
    [InlineData(null, "Ann Lee", false)]
    [InlineData("not-an-email", "Ann Lee", false)]
    [InlineData("a@example.edu", "   ", false)]
    public void The_create_student_validator_applies_the_admin_field_rules(string? email, string? name, bool valid) =>
        new CreateStudentAccountRequestValidator().Validate(new CreateStudentAccountRequest(email, name, null, null)).IsValid.ShouldBe(valid);
}
