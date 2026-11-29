using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Admin;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Tests.Features.Admin;

/// <summary>
/// D103 at service level with fake ports: assigning CourseDirector needs a department, moves the user into it and hands
/// the department's active offerings over in the same transaction. (Which offerings count as "active" is the gateway's
/// query; it is covered by the integration tests.)
/// </summary>
public sealed class AdminRoleHandoverTests
{
    private readonly IAdminAccountGateway _accounts = Substitute.For<IAdminAccountGateway>();
    private readonly IOfferingHandoverGateway _handover = Substitute.For<IOfferingHandoverGateway>();
    private readonly ISessionGateway _sessions = Substitute.For<ISessionGateway>();
    private readonly IAuditLogger _audit = Substitute.For<IAuditLogger>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IUnitOfWorkTransaction _transaction = Substitute.For<IUnitOfWorkTransaction>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IClock _clock = Substitute.For<IClock>();
    private readonly Guid _actor = Guid.NewGuid();
    private readonly Guid _target = Guid.NewGuid();
    private readonly Guid _department = Guid.NewGuid();
    private readonly Guid _oldDirector = Guid.NewGuid();
    private readonly AdminRoleService _roles;

    public AdminRoleHandoverTests()
    {
        _currentUser.UserId.Returns(_actor);
        _clock.UtcNow.Returns(new DateTimeOffset(2026, 3, 1, 23, 30, 0, TimeSpan.Zero));
        _unitOfWork.BeginTransactionAsync(Arg.Any<CancellationToken>()).Returns(_transaction);
        _accounts.FindAsync(_target, Arg.Any<CancellationToken>())
            .Returns(new AdminAccountState(_target, "t@example.edu", "Target Person", null, null, true));
        _accounts.AssignGlobalRoleAsync(_target, RoleNames.CourseDirector, _actor, Arg.Any<CancellationToken>()).Returns(RoleAssignOutcome.Assigned);
        _accounts.AssignGlobalRoleAsync(_target, RoleNames.SystemAdmin, _actor, Arg.Any<CancellationToken>()).Returns(RoleAssignOutcome.Assigned);
        _accounts.GetAsync(_target, Arg.Any<CancellationToken>()).Returns(
            new AdminUserDto(_target, "t@example.edu", "Target Person", null, null, true, false, false, DateTimeOffset.UnixEpoch, []));
        _handover.DepartmentExistsAsync(_department, Arg.Any<CancellationToken>()).Returns(true);
        _handover.HandOverAsync(Arg.Any<Guid>(), _target, _actor, Arg.Any<CancellationToken>()).Returns(true);
        _roles = new AdminRoleService(_accounts, new DirectorHandover(_accounts, _handover, _audit, _clock), _sessions, _audit, _unitOfWork, _currentUser);
    }

    private void GivenActiveOfferings(params HandoverOffering[] offerings) =>
        _handover.ListActiveOfferingsAsync(_department, Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(offerings);

    private async Task NothingWasChangedAsync()
    {
        await _handover.DidNotReceiveWithAnyArgs().HandOverAsync(default, default, default, default);
        await _accounts.DidNotReceiveWithAnyArgs().SetDepartmentAsync(default, default, default);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
        await _transaction.DidNotReceiveWithAnyArgs().CommitAsync(default);
        _audit.DidNotReceiveWithAnyArgs().Add(default!);
    }

    [Fact]
    public async Task Course_director_without_a_department_is_a_400_on_department_id_and_changes_nothing()
    {
        var result = await _roles.AssignAsync(_target, new AssignRoleRequest(RoleNames.CourseDirector, null), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Validation);
        result.Error.Fields!.ShouldContainKey("departmentId");
        await _accounts.DidNotReceiveWithAnyArgs().AssignGlobalRoleAsync(default, default!, default, default);
        await NothingWasChangedAsync();

        var empty = await _roles.AssignAsync(_target, new AssignRoleRequest(RoleNames.CourseDirector, Guid.Empty), CancellationToken.None);
        empty.Error!.Fields!.ShouldContainKey("departmentId");
    }

    [Theory]
    [InlineData(RoleNames.StudentsAdmin)]
    [InlineData(RoleNames.SystemAdmin)]
    public async Task Other_roles_refuse_a_department(string role)
    {
        var result = await _roles.AssignAsync(_target, new AssignRoleRequest(role, _department), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Validation);
        result.Error.Fields!.ShouldContainKey("departmentId");
        await _accounts.DidNotReceiveWithAnyArgs().AssignGlobalRoleAsync(default, default!, default, default);
        await NothingWasChangedAsync();
    }

    [Fact]
    public async Task An_unknown_or_deleted_department_is_department_not_found_on_department_id_and_changes_nothing()
    {
        var unknown = Guid.NewGuid();
        _handover.DepartmentExistsAsync(unknown, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _roles.AssignAsync(_target, new AssignRoleRequest(RoleNames.CourseDirector, unknown), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Validation);
        result.Error.Code.ShouldBe("department.not_found");
        result.Error.Fields!.ShouldContainKey("departmentId");
        await _accounts.DidNotReceiveWithAnyArgs().AssignGlobalRoleAsync(default, default!, default, default);
        await NothingWasChangedAsync();
    }

    [Fact]
    public async Task Other_roles_assign_as_before_without_any_handover()
    {
        var result = await _roles.AssignAsync(_target, new AssignRoleRequest(RoleNames.SystemAdmin), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        await _handover.DidNotReceiveWithAnyArgs().ListActiveOfferingsAsync(default, default, default);
        await _handover.DidNotReceiveWithAnyArgs().HandOverAsync(default, default, default, default);
        await _accounts.DidNotReceiveWithAnyArgs().SetDepartmentAsync(default, default, default);
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.RoleAssign));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Course_director_takes_the_departments_active_offerings_joins_the_department_and_everything_is_audited_in_one_save()
    {
        var one = new HandoverOffering(Guid.NewGuid(), _oldDirector);
        var two = new HandoverOffering(Guid.NewGuid(), Guid.NewGuid());
        GivenActiveOfferings(one, two);

        var result = await _roles.AssignAsync(_target, new AssignRoleRequest(RoleNames.CourseDirector, _department), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        // "Today" is the UTC date of the clock (2026-03-01 23:30 UTC), not the local date.
        await _handover.Received(1).ListActiveOfferingsAsync(_department, new DateOnly(2026, 3, 1), Arg.Any<CancellationToken>());
        await _accounts.Received(1).SetDepartmentAsync(_target, _department, Arg.Any<CancellationToken>());
        await _handover.Received(1).HandOverAsync(one.OfferingId, _target, _actor, Arg.Any<CancellationToken>());
        await _handover.Received(1).HandOverAsync(two.OfferingId, _target, _actor, Arg.Any<CancellationToken>());
        await _handover.Received(2).HandOverAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());

        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.RoleAssign && e.EntityId == _target.ToString()));
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e =>
            e.Action == AuditActions.UserUpdate
            && (Guid?)e.NewValues!["departmentId"] == _department
            && e.OldValues!["departmentId"] == null));
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e =>
            e.Action == AuditActions.OfferingDirectorChange
            && e.EntityType == "offering"
            && e.EntityId == one.OfferingId.ToString()
            && (Guid)e.NewValues!["courseDirectorId"]! == _target
            && (Guid)e.OldValues!["courseDirectorId"]! == _oldDirector));
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.OfferingDirectorChange && e.EntityId == two.OfferingId.ToString()));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        await _transaction.Received(1).CommitAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_department_with_no_active_offerings_still_moves_the_user_and_hands_over_nothing()
    {
        GivenActiveOfferings();

        var result = await _roles.AssignAsync(_target, new AssignRoleRequest(RoleNames.CourseDirector, _department), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        await _accounts.Received(1).SetDepartmentAsync(_target, _department, Arg.Any<CancellationToken>());
        await _handover.DidNotReceiveWithAnyArgs().HandOverAsync(default, default, default, default);
        await _handover.DidNotReceiveWithAnyArgs().HasLiveEnrolmentOnAnyAsync(default, default!, default);
        _audit.DidNotReceive().Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.OfferingDirectorChange));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_user_already_in_the_department_gets_no_department_audit_row()
    {
        _accounts.FindAsync(_target, Arg.Any<CancellationToken>())
            .Returns(new AdminAccountState(_target, "t@example.edu", "Target Person", null, _department, true));
        GivenActiveOfferings();

        var result = await _roles.AssignAsync(_target, new AssignRoleRequest(RoleNames.CourseDirector, _department), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        await _accounts.DidNotReceiveWithAnyArgs().SetDepartmentAsync(default, default, default);
        _audit.DidNotReceive().Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.UserUpdate));
    }

    [Fact]
    public async Task A_student_of_one_of_the_offerings_makes_the_whole_assignment_a_409_and_nothing_is_saved()
    {
        var one = new HandoverOffering(Guid.NewGuid(), _oldDirector);
        var two = new HandoverOffering(Guid.NewGuid(), _oldDirector);
        GivenActiveOfferings(one, two);
        _handover.HasLiveEnrolmentOnAnyAsync(
                _target, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(one.OfferingId) && ids.Contains(two.OfferingId)), Arg.Any<CancellationToken>())
            .Returns(true);

        var result = await _roles.AssignAsync(_target, new AssignRoleRequest(RoleNames.CourseDirector, _department), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Conflict);
        result.Error.Code.ShouldBe("course_director.enrolled_student");
        await _handover.Received(1).LockOfferingsAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
        await NothingWasChangedAsync(); // no handover, no department change, no audit, no save, no commit (the transaction rolls back)
    }

    [Fact]
    public async Task Holding_the_role_already_is_still_a_409_and_changes_nothing()
    {
        _accounts.AssignGlobalRoleAsync(_target, RoleNames.CourseDirector, _actor, Arg.Any<CancellationToken>()).Returns(RoleAssignOutcome.AlreadyHeld);
        GivenActiveOfferings(new HandoverOffering(Guid.NewGuid(), _oldDirector));

        var result = await _roles.AssignAsync(_target, new AssignRoleRequest(RoleNames.CourseDirector, _department), CancellationToken.None);

        result.Error!.Code.ShouldBe("role.already_assigned");
        await NothingWasChangedAsync();
    }

    [Fact]
    public async Task A_deactivated_account_cannot_become_course_director()
    {
        _accounts.FindAsync(_target, Arg.Any<CancellationToken>())
            .Returns(new AdminAccountState(_target, "t@example.edu", "Target Person", null, null, false));

        var result = await _roles.AssignAsync(_target, new AssignRoleRequest(RoleNames.CourseDirector, _department), CancellationToken.None);

        result.Error!.Code.ShouldBe("user.inactive");
        await NothingWasChangedAsync();
    }
}
