using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Admin;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Application.Features.Enrolments;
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
    private readonly IOfferingHandoverGateway _handoverGateway = Substitute.For<IOfferingHandoverGateway>();
    private readonly IAutoEnrolmentGateway _autoGateway = Substitute.For<IAutoEnrolmentGateway>();
    private readonly IEnrolmentGateway _enrolmentGateway = Substitute.For<IEnrolmentGateway>();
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
        var handover = new DirectorHandover(_accounts, _handoverGateway, _audit, _clock);
        _roles = new AdminRoleService(_accounts, handover, _sessions, _audit, _unitOfWork, _currentUser);
        _users = new AdminUserService(
            _accounts, _sessions, _audit, _unitOfWork, _currentUser, _clock, handover,
            new DepartmentAutoEnrolment(_autoGateway, _handoverGateway, _enrolmentGateway, _audit, _clock));
    }

    [Theory]
    [InlineData(RoleNames.TA)]
    [InlineData(RoleNames.Student)]
    [InlineData("Wizard")]
    [InlineData("")]
    public async Task Assign_refuses_every_role_outside_course_director_lecturer_students_admin_and_system_admin(string role)
    {
        var result = await _roles.AssignAsync(_target, new AssignRoleRequest(role), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Validation);
        result.Error.Code.ShouldBe("role.not_assignable");
        await _accounts.DidNotReceiveWithAnyArgs().AssignGlobalRoleAsync(default, default!, default, default);
        _audit.DidNotReceiveWithAnyArgs().Add(default!);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Fact]
    public async Task Lecturer_is_assignable_as_a_global_marker_without_a_department()
    {
        _accounts.AssignGlobalRoleAsync(_target, RoleNames.Lecturer, _actor, Arg.Any<CancellationToken>()).Returns(RoleAssignOutcome.Assigned);
        _accounts.GetAsync(_target, Arg.Any<CancellationToken>()).Returns(
            new AdminUserDto(_target, "t@example.edu", "Target Person", null, null, true, false, false, DateTimeOffset.UnixEpoch, []));

        var result = await _roles.AssignAsync(_target, new AssignRoleRequest(RoleNames.Lecturer), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        await _accounts.Received(1).AssignGlobalRoleAsync(_target, RoleNames.Lecturer, _actor, Arg.Any<CancellationToken>());
        await _handoverGateway.DidNotReceiveWithAnyArgs().ListActiveOfferingsAsync(default, default, default); // no handover for a Lecturer
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.RoleAssign));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Lecturer_refuses_a_department()
    {
        var result = await _roles.AssignAsync(_target, new AssignRoleRequest(RoleNames.Lecturer, Guid.NewGuid()), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Validation);
        result.Error.Fields!.ShouldContainKey("departmentId");
        await _accounts.DidNotReceiveWithAnyArgs().AssignGlobalRoleAsync(default, default!, default, default);
    }

    [Fact]
    public async Task Revoking_lecturer_also_ends_the_course_scope_lecturer_rows_and_audits_the_offerings()
    {
        var offering = Guid.NewGuid();
        _accounts.HoldsGlobalRoleAsync(_target, RoleNames.Lecturer, Arg.Any<CancellationToken>()).Returns(true);
        _accounts.RevokeGlobalRoleAsync(_target, RoleNames.Lecturer, Arg.Any<CancellationToken>()).Returns(true);
        _accounts.RevokeCourseScopeRolesAsync(_target, RoleNames.Lecturer, Arg.Any<CancellationToken>()).Returns([offering]);

        var result = await _roles.RevokeAsync(_target, RoleNames.Lecturer, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        await _accounts.Received(1).RevokeCourseScopeRolesAsync(_target, RoleNames.Lecturer, Arg.Any<CancellationToken>());
        await _accounts.DidNotReceiveWithAnyArgs().RevokeCourseDirectorScopeRolesAsync(default, default);
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e =>
            e.Action == AuditActions.RoleRevoke
            && ((string[])e.OldValues!["lecturerOfferings"]!).Single() == offering.ToString()
            && ((string[])e.NewValues!["lecturerOfferings"]!).Length == 0));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Revoking_lecturer_with_no_course_rows_leaves_the_audit_without_offerings()
    {
        _accounts.HoldsGlobalRoleAsync(_target, RoleNames.Lecturer, Arg.Any<CancellationToken>()).Returns(true);
        _accounts.RevokeGlobalRoleAsync(_target, RoleNames.Lecturer, Arg.Any<CancellationToken>()).Returns(true);
        _accounts.RevokeCourseScopeRolesAsync(_target, RoleNames.Lecturer, Arg.Any<CancellationToken>()).Returns([]);

        (await _roles.RevokeAsync(_target, RoleNames.Lecturer, CancellationToken.None)).IsSuccess.ShouldBeTrue();

        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.RoleRevoke && !e.OldValues!.ContainsKey("lecturerOfferings")));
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

    // ---------- delete (soft) ----------

    private void GivenDeletable(bool directsActiveOffering = false)
    {
        _accounts.DirectsActiveOfferingAsync(_target, Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(directsActiveOffering);
    }

    private async Task NothingWasDeletedAsync()
    {
        await _accounts.DidNotReceiveWithAnyArgs().MarkDeletedAsync(default, default);
        await _accounts.DidNotReceiveWithAnyArgs().RevokeAllRolesAsync(default, default);
        await _sessions.DidNotReceiveWithAnyArgs().RevokeAllExceptAsync(default, default, default);
        _audit.DidNotReceiveWithAnyArgs().Add(default!);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Fact]
    public async Task Deleting_an_account_ends_every_role_revokes_every_session_marks_it_deleted_and_audits_in_one_save()
    {
        var offering = Guid.NewGuid();
        GivenDeletable();
        _accounts.RevokeAllRolesAsync(_target, Arg.Any<CancellationToken>()).Returns(
            [new EndedRole(RoleNames.Lecturer, "global", null), new EndedRole(RoleNames.TA, "course", offering)]);
        _sessions.RevokeAllExceptAsync(_target, null, Arg.Any<CancellationToken>()).Returns(2);

        var result = await _users.DeleteAsync(_target, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        await _accounts.Received(1).MarkDeletedAsync(_target, Arg.Any<CancellationToken>());
        await _accounts.Received(1).RevokeAllRolesAsync(_target, Arg.Any<CancellationToken>());
        await _sessions.Received(1).RevokeAllExceptAsync(_target, null, Arg.Any<CancellationToken>());
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e =>
            e.Action == AuditActions.UserDelete
            && e.UserId == _actor
            && e.EntityId == _target.ToString()
            && ((string[])e.OldValues!["roles"]!).Contains($"TA@{offering}")
            && ((string[])e.OldValues!["roles"]!).Contains("Lecturer")
            && !e.OldValues.ContainsKey("email")));
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.SessionRevoke));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Deleting_an_unknown_account_is_404_and_changes_nothing()
    {
        var unknown = Guid.NewGuid();
        _accounts.FindAsync(unknown, Arg.Any<CancellationToken>()).Returns((AdminAccountState?)null);

        var result = await _users.DeleteAsync(unknown, CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.NotFound);
        result.Error.Code.ShouldBe("user.not_found");
        await NothingWasDeletedAsync();
    }

    [Fact]
    public async Task Deleting_your_own_account_is_a_409_and_changes_nothing()
    {
        _accounts.FindAsync(_actor, Arg.Any<CancellationToken>()).Returns(new AdminAccountState(_actor, "a@example.edu", "Admin", null, null, true));

        var result = await _users.DeleteAsync(_actor, CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Conflict);
        result.Error.Code.ShouldBe("user.delete_self");
        await NothingWasDeletedAsync();
    }

    [Fact]
    public async Task Deleting_the_last_active_system_admin_is_a_409_and_changes_nothing()
    {
        GivenDeletable();
        _accounts.HoldsGlobalRoleAsync(_target, RoleNames.SystemAdmin, Arg.Any<CancellationToken>()).Returns(true);
        _accounts.CountActiveSystemAdminsAsync(_target, Arg.Any<CancellationToken>()).Returns(0);

        var result = await _users.DeleteAsync(_target, CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Conflict);
        result.Error.Code.ShouldBe("role.last_system_admin");
        await _accounts.Received(1).LockSystemAdminChangesAsync(Arg.Any<CancellationToken>());
        await NothingWasDeletedAsync();
    }

    [Fact]
    public async Task Deleting_a_system_admin_is_fine_while_another_active_one_exists()
    {
        GivenDeletable();
        _accounts.HoldsGlobalRoleAsync(_target, RoleNames.SystemAdmin, Arg.Any<CancellationToken>()).Returns(true);
        _accounts.CountActiveSystemAdminsAsync(_target, Arg.Any<CancellationToken>()).Returns(1);

        (await _users.DeleteAsync(_target, CancellationToken.None)).IsSuccess.ShouldBeTrue();

        await _accounts.Received(1).MarkDeletedAsync(_target, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Deleting_a_deactivated_system_admin_does_not_need_another_admin()
    {
        GivenDeletable();
        _accounts.FindAsync(_target, Arg.Any<CancellationToken>()).Returns(new AdminAccountState(_target, "t@example.edu", "Target Person", null, null, false));
        _accounts.HoldsGlobalRoleAsync(_target, RoleNames.SystemAdmin, Arg.Any<CancellationToken>()).Returns(true);
        _accounts.CountActiveSystemAdminsAsync(_target, Arg.Any<CancellationToken>()).Returns(0);

        (await _users.DeleteAsync(_target, CancellationToken.None)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Deleting_a_director_of_an_active_offering_is_a_409_and_changes_nothing()
    {
        GivenDeletable(directsActiveOffering: true);

        var result = await _users.DeleteAsync(_target, CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Conflict);
        result.Error.Code.ShouldBe("user.directs_active_offerings");
        // "Today" is the UTC date of the clock.
        await _accounts.Received(1).DirectsActiveOfferingAsync(_target, new DateOnly(2026, 1, 1), Arg.Any<CancellationToken>());
        await NothingWasDeletedAsync();
    }

    // ---------- Course Director at account creation (D103 shared handover) ----------

    private readonly Guid _department = Guid.NewGuid();

    private Guid GivenCreatable()
    {
        var newId = Guid.NewGuid();
        _accounts.CreateAsync(Arg.Any<NewAccount>(), _actor, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Result<CreatedAccount>.Ok(new CreatedAccount(newId, TemporaryPassword)));
        _accounts.GetAsync(newId, Arg.Any<CancellationToken>()).Returns(
            new AdminUserDto(newId, "n@example.edu", "New Person", null, _department, true, true, false, DateTimeOffset.UnixEpoch, []));
        _handoverGateway.DepartmentExistsAsync(_department, Arg.Any<CancellationToken>()).Returns(true);
        _handoverGateway.HandOverAsync(Arg.Any<Guid>(), newId, _actor, Arg.Any<CancellationToken>()).Returns(true);
        return newId;
    }

    [Fact]
    public async Task Creating_a_course_director_without_a_department_is_department_required_and_creates_nothing()
    {
        foreach (var department in new Guid?[] { null, Guid.Empty })
        {
            var result = await _users.CreateAsync(
                new CreateUserRequest("n@example.edu", "New Person", null, department, RoleNames.CourseDirector), CancellationToken.None);

            result.Error!.Kind.ShouldBe(ErrorKind.Validation);
            result.Error.Code.ShouldBe("department.required");
            result.Error.Fields!.ShouldContainKey("departmentId");
        }

        await _accounts.DidNotReceiveWithAnyArgs().CreateAsync(default!, default, default, default);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Fact]
    public async Task Creating_a_course_director_in_an_unknown_department_is_department_not_found_and_creates_nothing()
    {
        _handoverGateway.DepartmentExistsAsync(_department, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _users.CreateAsync(
            new CreateUserRequest("n@example.edu", "New Person", null, _department, RoleNames.CourseDirector), CancellationToken.None);

        result.Error!.Code.ShouldBe("department.not_found");
        result.Error.Fields!.ShouldContainKey("departmentId");
        await _accounts.DidNotReceiveWithAnyArgs().CreateAsync(default!, default, default, default);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Fact]
    public async Task Creating_a_course_director_hands_over_the_departments_active_offerings_in_the_same_save()
    {
        var newId = GivenCreatable();
        var oldDirector = Guid.NewGuid();
        var one = new HandoverOffering(Guid.NewGuid(), oldDirector);
        var two = new HandoverOffering(Guid.NewGuid(), oldDirector);
        _handoverGateway.ListActiveOfferingsAsync(_department, Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns([one, two]);

        var result = await _users.CreateAsync(
            new CreateUserRequest("n@example.edu", "New Person", null, _department, RoleNames.CourseDirector), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        await _accounts.Received(1).CreateAsync(
            Arg.Is<NewAccount>(a => a.MarkerRole == RoleNames.CourseDirector && a.DepartmentId == _department), _actor, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        await _handoverGateway.Received(1).HandOverAsync(one.OfferingId, newId, _actor, Arg.Any<CancellationToken>());
        await _handoverGateway.Received(1).HandOverAsync(two.OfferingId, newId, _actor, Arg.Any<CancellationToken>());
        await _accounts.DidNotReceiveWithAnyArgs().SetDepartmentAsync(default, default, default); // the new account already has the department
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e =>
            e.Action == AuditActions.UserCreate
            && ((string[])e.NewValues!["handedOverOfferings"]!).Length == 2
            && !e.NewValues.Values.Any(v => v != null && v.ToString()!.Contains(TemporaryPassword, StringComparison.Ordinal))));
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.OfferingDirectorChange && e.EntityId == one.OfferingId.ToString()));
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.OfferingDirectorChange && e.EntityId == two.OfferingId.ToString()));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_failed_handover_at_creation_saves_nothing()
    {
        GivenCreatable();
        var offering = new HandoverOffering(Guid.NewGuid(), Guid.NewGuid());
        _handoverGateway.ListActiveOfferingsAsync(_department, Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns([offering]);
        _handoverGateway.HasLiveEnrolmentOnAnyAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(true);

        var result = await _users.CreateAsync(
            new CreateUserRequest("n@example.edu", "New Person", null, _department, RoleNames.CourseDirector), CancellationToken.None);

        result.Error!.Code.ShouldBe("course_director.enrolled_student");
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
        _audit.DidNotReceiveWithAnyArgs().Add(default!);
    }

    [Theory]
    [InlineData(RoleNames.StudentsAdmin)]
    [InlineData(RoleNames.SystemAdmin)]
    [InlineData("Wizard")]
    public async Task Creating_with_any_other_role_is_refused(string role)
    {
        var result = await _users.CreateAsync(new CreateUserRequest("n@example.edu", "New Person", null, null, role), CancellationToken.None);

        result.Error!.Code.ShouldBe("role.not_assignable");
        await _accounts.DidNotReceiveWithAnyArgs().CreateAsync(default!, default, default, default);
    }

    [Fact]
    public async Task Creating_a_student_account_with_a_department_does_no_handover()
    {
        var newId = GivenCreatable();

        var result = await _users.CreateAsync(new CreateUserRequest("n@example.edu", "New Person", null, _department, "Student"), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        // The department's offerings ARE listed now (D109 auto-enrolment), but no director is changed.
        await _handoverGateway.DidNotReceiveWithAnyArgs().HandOverAsync(default, default, default, default);
        _audit.DidNotReceive().Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.OfferingDirectorChange));
        newId.ShouldNotBe(Guid.Empty);
    }
}
