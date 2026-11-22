using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Enrolments;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;

namespace SecureLearn.Application.Tests.Features.Enrolments;

/// <summary>The S8 enrolment rules at service level with fake ports (HTTP behaviour: integration tests).</summary>
public sealed class EnrolmentServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly IEnrolmentGateway _gateway = Substitute.For<IEnrolmentGateway>();
    private readonly IAuditLogger _audit = Substitute.For<IAuditLogger>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IClock _clock = Substitute.For<IClock>();
    private readonly Guid _admin = Guid.NewGuid();
    private readonly Guid _offering = Guid.NewGuid();
    private readonly Guid _student = Guid.NewGuid();
    private readonly EnrolmentService _service;

    public EnrolmentServiceTests()
    {
        _currentUser.UserId.Returns(_admin);
        _clock.UtcNow.Returns(Now);
        _unitOfWork.BeginTransactionAsync(Arg.Any<CancellationToken>()).Returns(Substitute.For<IUnitOfWorkTransaction>());
        _unitOfWork.TrySaveChangesAsync(Arg.Any<CancellationToken>()).Returns(true);
        _gateway.OfferingExistsAsync(_offering, Arg.Any<CancellationToken>()).Returns(true);
        _service = new EnrolmentService(_gateway, _audit, _unitOfWork, _currentUser, _clock);
    }

    private void Target(bool active = true, params string[] roles) =>
        _gateway.FindTargetAsync(_student, Arg.Any<CancellationToken>())
            .Returns(new StudentTarget(_student, "Stu Dent", "U-1", active, new HashSet<string>(roles, StringComparer.Ordinal)));

    private Enrolment Existing(EnrolmentStatus status)
    {
        var enrolment = Enrolment.Enrol(_student, _offering, _admin, Now);
        if (status != EnrolmentStatus.Active)
        {
            enrolment.ChangeStatus(status);
        }

        _gateway.FindEnrolmentOfferingAsync(enrolment.Id, Arg.Any<CancellationToken>()).Returns(_offering);
        _gateway.FindEnrolmentAsync(enrolment.Id, Arg.Any<CancellationToken>()).Returns(enrolment);
        _gateway.GetEnrolmentAsync(enrolment.Id, Arg.Any<CancellationToken>())
            .Returns(call => new EnrolmentDto(enrolment.Id, _offering, _student, "Stu Dent", "U-1", EnrolmentStatuses.ToText(enrolment.Status), Now));
        return enrolment;
    }

    [Fact]
    public async Task Enrol_takes_the_offering_lock_before_it_reads_staff_and_enrolments()
    {
        Target(true, RoleNames.Student);

        var result = await _service.EnrolAsync(_offering, new EnrolStudentRequest(_student), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        Received.InOrder(() =>
        {
            _gateway.LockOfferingMembershipAsync(_offering, Arg.Any<CancellationToken>());
            _gateway.HasStaffRoleAsync(_student, _offering, Arg.Any<CancellationToken>());
            _gateway.EnrolmentExistsAsync(_student, _offering, Arg.Any<CancellationToken>());
            _gateway.AddEnrolment(Arg.Any<Enrolment>());
        });
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.StudentAssign && e.UserId == _admin));
    }

    [Fact]
    public async Task Enrol_refuses_staff_of_the_offering_with_409_and_writes_nothing()
    {
        Target(true, RoleNames.Student);
        _gateway.HasStaffRoleAsync(_student, _offering, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _service.EnrolAsync(_offering, new EnrolStudentRequest(_student), CancellationToken.None);

        result.Error!.Code.ShouldBe("enrolment.self_grading");
        result.Error.Kind.ShouldBe(ErrorKind.Conflict);
        _gateway.DidNotReceiveWithAnyArgs().AddEnrolment(default!);
        _audit.DidNotReceiveWithAnyArgs().Add(default!);
    }

    [Theory]
    [InlineData(false, new[] { RoleNames.Student })]
    [InlineData(true, new[] { RoleNames.TA })]
    [InlineData(true, new[] { RoleNames.Student, RoleNames.StudentsAdmin })]
    [InlineData(true, new[] { RoleNames.Student, RoleNames.SystemAdmin })]
    public async Task Enrol_answers_not_found_for_anyone_who_is_not_an_enrollable_student(bool active, string[] roles)
    {
        Target(active, roles);

        var result = await _service.EnrolAsync(_offering, new EnrolStudentRequest(_student), CancellationToken.None);

        result.Error!.Code.ShouldBe("student.target_not_found");
        result.Error.Kind.ShouldBe(ErrorKind.NotFound);
        _gateway.DidNotReceiveWithAnyArgs().AddEnrolment(default!);
    }

    [Fact]
    public async Task Enrol_reports_a_unique_index_race_as_a_conflict()
    {
        Target(true, RoleNames.Student);
        _unitOfWork.TrySaveChangesAsync(Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.EnrolAsync(_offering, new EnrolStudentRequest(_student), CancellationToken.None);

        result.Error!.Code.ShouldBe("enrolment.exists");
    }

    [Fact]
    public async Task Enrol_without_a_signed_in_user_is_unauthorized_and_touches_nothing()
    {
        _currentUser.UserId.Returns((Guid?)null);

        var result = await _service.EnrolAsync(_offering, new EnrolStudentRequest(_student), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Unauthorized);
        await _gateway.DidNotReceiveWithAnyArgs().LockOfferingMembershipAsync(default, default);
    }

    [Theory]
    [InlineData(EnrolmentStatus.Active, "withdrawn", true)]
    [InlineData(EnrolmentStatus.Active, "completed", true)]
    [InlineData(EnrolmentStatus.Withdrawn, "active", true)]
    [InlineData(EnrolmentStatus.Active, "active", false)]
    [InlineData(EnrolmentStatus.Withdrawn, "completed", false)]
    [InlineData(EnrolmentStatus.Completed, "active", false)]
    [InlineData(EnrolmentStatus.Completed, "withdrawn", false)]
    public async Task Change_status_follows_the_domain_moves_and_an_invalid_one_is_a_409_without_audit(
        EnrolmentStatus from, string to, bool allowed)
    {
        Target(true, RoleNames.Student);
        var enrolment = Existing(from);

        var result = await _service.ChangeStatusAsync(enrolment.Id, new ChangeEnrolmentStatusRequest(to), CancellationToken.None);

        result.IsSuccess.ShouldBe(allowed);
        if (allowed)
        {
            _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.EnrolmentUpdate));
            await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
        }
        else
        {
            result.Error!.Code.ShouldBe("enrolment.invalid_transition");
            result.Error.Kind.ShouldBe(ErrorKind.Conflict);
            enrolment.Status.ShouldBe(from);
            _audit.DidNotReceiveWithAnyArgs().Add(default!);
            await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
        }
    }

    [Fact]
    public async Task Re_activating_takes_the_lock_and_is_refused_when_the_student_is_staff_on_the_offering()
    {
        Target(true, RoleNames.Student);
        var enrolment = Existing(EnrolmentStatus.Withdrawn);
        _gateway.HasStaffRoleAsync(_student, _offering, Arg.Any<CancellationToken>()).Returns(true);

        var result = await _service.ChangeStatusAsync(enrolment.Id, new ChangeEnrolmentStatusRequest("active"), CancellationToken.None);

        result.Error!.Code.ShouldBe("enrolment.self_grading");
        enrolment.Status.ShouldBe(EnrolmentStatus.Withdrawn);
        await _gateway.Received(1).LockOfferingMembershipAsync(_offering, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Withdrawing_does_not_look_at_staff_roles_at_all()
    {
        Target(true, RoleNames.Student);
        var enrolment = Existing(EnrolmentStatus.Active);

        var result = await _service.ChangeStatusAsync(enrolment.Id, new ChangeEnrolmentStatusRequest("withdrawn"), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        await _gateway.DidNotReceiveWithAnyArgs().HasStaffRoleAsync(default, default, default);
    }

    [Fact]
    public async Task Change_status_of_an_unknown_enrolment_is_not_found_and_an_unknown_status_is_validation()
    {
        var unknown = await _service.ChangeStatusAsync(Guid.NewGuid(), new ChangeEnrolmentStatusRequest("withdrawn"), CancellationToken.None);
        var bad = await _service.ChangeStatusAsync(Guid.NewGuid(), new ChangeEnrolmentStatusRequest("Withdrawn"), CancellationToken.None);

        unknown.Error!.Kind.ShouldBe(ErrorKind.NotFound);
        bad.Error!.Kind.ShouldBe(ErrorKind.Validation);
    }

    [Theory]
    [InlineData("active")]
    [InlineData("withdrawn")]
    [InlineData("completed")]
    public void Status_text_round_trips(string text)
    {
        EnrolmentStatuses.TryParse(text, out var status).ShouldBeTrue();
        EnrolmentStatuses.ToText(status).ShouldBe(text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Active")]
    [InlineData("0")]
    [InlineData(" active")]
    public void Status_text_is_an_exact_allow_list(string? text) =>
        EnrolmentStatuses.TryParse(text, out _).ShouldBeFalse();
}
