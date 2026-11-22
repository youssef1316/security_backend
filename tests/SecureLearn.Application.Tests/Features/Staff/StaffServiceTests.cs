using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Staff;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Tests.Features.Staff;

/// <summary>The S7 staff rules at service level with fake ports (HTTP behaviour: integration tests).</summary>
public sealed class StaffServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly IStaffAssignmentGateway _gateway = Substitute.For<IStaffAssignmentGateway>();
    private readonly IAuditLogger _audit = Substitute.For<IAuditLogger>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IClock _clock = Substitute.For<IClock>();
    private readonly Guid _director = Guid.NewGuid();
    private readonly Guid _offering = Guid.NewGuid();
    private readonly Guid _person = Guid.NewGuid();
    private readonly StaffService _service;

    public StaffServiceTests()
    {
        _currentUser.UserId.Returns(_director);
        _clock.UtcNow.Returns(Now);
        _unitOfWork.BeginTransactionAsync(Arg.Any<CancellationToken>()).Returns(Substitute.For<IUnitOfWorkTransaction>());
        _unitOfWork.TrySaveChangesAsync(Arg.Any<CancellationToken>()).Returns(true);
        _gateway.AssignAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<DateTimeOffset?>(), Arg.Any<CancellationToken>())
            .Returns(StaffAssignOutcome.Assigned);
        _service = new StaffService(_gateway, _audit, _unitOfWork, _currentUser, _clock);
    }

    private void Target(bool active = true, params string[] roles) =>
        _gateway.FindTargetAsync(_person, Arg.Any<CancellationToken>())
            .Returns(new StaffTarget(_person, "Tess Assistant", "U-1", active, new HashSet<string>(roles, StringComparer.Ordinal)));

    [Theory]
    [InlineData(RoleNames.CourseDirector)]
    [InlineData(RoleNames.StudentsAdmin)]
    [InlineData(RoleNames.SystemAdmin)]
    [InlineData(RoleNames.Student)]
    [InlineData("ta")]
    [InlineData("")]
    public async Task Assign_and_revoke_refuse_every_role_but_ta_and_lecturer_before_touching_anything(string role)
    {
        var assign = await _service.AssignAsync(_offering, new AssignStaffRequest(_person, role, null), CancellationToken.None);
        var revoke = await _service.RevokeAsync(_offering, _person, role, CancellationToken.None);

        assign.Error!.Code.ShouldBe("role.not_assignable");
        revoke.Error!.Code.ShouldBe("role.not_assignable");
        await _gateway.DidNotReceiveWithAnyArgs().AssignAsync(default, default!, default, default, default, default);
        await _gateway.DidNotReceiveWithAnyArgs().RevokeAsync(default, default!, default, default);
        _audit.DidNotReceiveWithAnyArgs().Add(default!);
    }

    [Fact]
    public async Task A_valid_until_that_is_not_in_the_future_is_a_validation_error()
    {
        Target(true, RoleNames.TA);

        var result = await _service.AssignAsync(_offering, new AssignStaffRequest(_person, "TA", Now), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Validation);
        await _gateway.DidNotReceiveWithAnyArgs().AssignAsync(default, default!, default, default, default, default);
    }

    [Fact]
    public async Task A_valid_until_with_an_offset_is_stored_as_utc()
    {
        Target(true, RoleNames.TA);
        var until = new DateTimeOffset(2026, 6, 1, 14, 0, 0, TimeSpan.FromHours(2));

        await _service.AssignAsync(_offering, new AssignStaffRequest(_person, "TA", until), CancellationToken.None);

        await _gateway.Received(1).AssignAsync(
            _person, "TA", _offering, _director, Arg.Is<DateTimeOffset?>(d => d == until && d!.Value.Offset == TimeSpan.Zero), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false, new[] { RoleNames.TA })]                                   // deactivated
    [InlineData(true, new[] { RoleNames.Student })]                               // no TA marker
    [InlineData(true, new[] { RoleNames.TA, RoleNames.SystemAdmin })]             // system roles are never staff
    [InlineData(true, new[] { RoleNames.TA, RoleNames.StudentsAdmin })]
    public async Task A_person_who_cannot_be_staffed_is_not_found(bool active, string[] roles)
    {
        Target(active, roles);

        var result = await _service.AssignAsync(_offering, new AssignStaffRequest(_person, "TA", null), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.NotFound);
        result.Error.Code.ShouldBe("staff.target_not_found");
        await _gateway.DidNotReceiveWithAnyArgs().AssignAsync(default, default!, default, default, default, default);
    }

    [Fact]
    public async Task A_person_with_an_active_or_completed_enrolment_is_a_conflict_and_nothing_is_assigned_audited_or_saved()
    {
        Target(true, RoleNames.TA, RoleNames.Student);
        _gateway.HasLiveEnrolmentAsync(_person, _offering, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _service.AssignAsync(_offering, new AssignStaffRequest(_person, "TA", null), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Conflict);
        result.Error.Code.ShouldBe("staff.self_grading");
        await _gateway.Received(1).LockOfferingMembershipAsync(_offering, Arg.Any<CancellationToken>());
        await _gateway.DidNotReceiveWithAnyArgs().AssignAsync(default, default!, default, default, default, default);
        _audit.DidNotReceiveWithAnyArgs().Add(default!);
        await _unitOfWork.DidNotReceiveWithAnyArgs().TrySaveChangesAsync(default);
    }

    [Fact]
    public async Task A_successful_assignment_is_audited_and_saved_once()
    {
        Target(true, RoleNames.Lecturer);

        var result = await _service.AssignAsync(_offering, new AssignStaffRequest(_person, "Lecturer", null), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value!.Role.ShouldBe("Lecturer");
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.StaffAssign && e.EntityId == _offering.ToString() && e.UserId == _director));
        await _unitOfWork.Received(1).TrySaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_existing_assignment_and_a_lost_race_are_both_a_conflict()
    {
        Target(true, RoleNames.TA);
        _gateway.AssignAsync(_person, "TA", _offering, _director, null, Arg.Any<CancellationToken>()).Returns(StaffAssignOutcome.AlreadyAssigned);
        var existing = await _service.AssignAsync(_offering, new AssignStaffRequest(_person, "TA", null), CancellationToken.None);
        existing.Error!.Code.ShouldBe("staff.already_assigned");

        _gateway.AssignAsync(_person, "TA", _offering, _director, null, Arg.Any<CancellationToken>()).Returns(StaffAssignOutcome.Assigned);
        _unitOfWork.TrySaveChangesAsync(Arg.Any<CancellationToken>()).Returns(false);
        var race = await _service.AssignAsync(_offering, new AssignStaffRequest(_person, "TA", null), CancellationToken.None);
        race.Error!.Kind.ShouldBe(ErrorKind.Conflict);
    }

    [Fact]
    public async Task Revoking_a_role_that_is_not_held_is_not_found_and_revoking_one_that_is_saves_and_audits()
    {
        var missing = await _service.RevokeAsync(_offering, _person, "TA", CancellationToken.None);
        missing.Error!.Kind.ShouldBe(ErrorKind.NotFound);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);

        _gateway.RevokeAsync(_person, "TA", _offering, Arg.Any<CancellationToken>()).Returns(true);
        var done = await _service.RevokeAsync(_offering, _person, "TA", CancellationToken.None);

        done.IsSuccess.ShouldBeTrue();
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.StaffRevoke));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }
}
