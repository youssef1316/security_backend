using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Features.Enrolments;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;

namespace SecureLearn.Application.Tests.Features.Enrolments;

/// <summary>
/// D109 at service level with fake ports: who is enrolled automatically, by whom, with which audit row, and what is skipped.
/// (The queries behind the gateway, such as "no enrolment row of any status", run against the database in the integration tests.)
/// </summary>
public sealed class DepartmentAutoEnrolmentTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 23, 30, 0, TimeSpan.Zero);

    private readonly IAutoEnrolmentGateway _auto = Substitute.For<IAutoEnrolmentGateway>();
    private readonly IOfferingHandoverGateway _offerings = Substitute.For<IOfferingHandoverGateway>();
    private readonly IEnrolmentGateway _enrolments = Substitute.For<IEnrolmentGateway>();
    private readonly IAuditLogger _audit = Substitute.For<IAuditLogger>();
    private readonly IClock _clock = Substitute.For<IClock>();
    private readonly Guid _actor = Guid.NewGuid();
    private readonly Guid _student = Guid.NewGuid();
    private readonly Guid _department = Guid.NewGuid();
    private readonly DepartmentAutoEnrolment _service;

    public DepartmentAutoEnrolmentTests()
    {
        _clock.UtcNow.Returns(Now);
        _offerings.DepartmentExistsAsync(_department, Arg.Any<CancellationToken>()).Returns(true);
        _service = new DepartmentAutoEnrolment(_auto, _offerings, _enrolments, _audit, _clock);
    }

    private static StudentTarget Target(Guid id, params string[] roles) =>
        new(id, "Some Person", null, true, new HashSet<string>(roles, StringComparer.Ordinal));

    private void GivenStudent(params string[] roles) =>
        _enrolments.FindTargetAsync(_student, Arg.Any<CancellationToken>()).Returns(Target(_student, roles));

    private void GivenActiveOfferings(params HandoverOffering[] offerings) =>
        _offerings.ListActiveOfferingsAsync(_department, Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()).Returns(offerings);

    private void GivenFreeOfferings(params Guid[] ids) =>
        _auto.ListOfferingsWithoutMembershipAsync(_student, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(ids);

    private void NothingWasEnrolled()
    {
        _enrolments.DidNotReceiveWithAnyArgs().AddEnrolment(default!);
        _audit.DidNotReceiveWithAnyArgs().Add(default!);
    }

    // ---------- trigger a: a new offering ----------

    [Fact]
    public async Task A_new_offering_enrols_the_eligible_students_of_the_department_as_the_caller_with_one_audit_row_each()
    {
        var offeringId = Guid.NewGuid();
        var director = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        _auto.ListEligibleStudentIdsAsync(_department, offeringId, director, Arg.Any<CancellationToken>()).Returns(new[] { first, second });

        var enrolled = await _service.EnrolDepartmentIntoNewOfferingAsync(
            offeringId, new DateOnly(2026, 12, 15), _department, director, director, CancellationToken.None);

        enrolled.ShouldBe([first, second]);
        _enrolments.Received(1).AddEnrolment(Arg.Is<Enrolment>(e =>
            e.StudentId == first && e.OfferingId == offeringId && e.EnrolledBy == director && e.Status == EnrolmentStatus.Active && e.EnrolledAt == Now));
        _enrolments.Received(1).AddEnrolment(Arg.Is<Enrolment>(e => e.StudentId == second && e.OfferingId == offeringId && e.EnrolledBy == director));
        _audit.Received(2).Add(Arg.Is<AuditEntry>(e =>
            e.Action == AuditActions.StudentAssign && e.UserId == director && e.EntityType == "enrolment"
            && (string?)e.NewValues!["source"] == DepartmentAutoEnrolment.Source
            && (string?)e.NewValues["status"] == "active"
            && (Guid?)e.NewValues["offeringId"] == offeringId
            && (Guid?)e.NewValues["departmentId"] == _department));
    }

    [Fact]
    public async Task A_new_offering_takes_the_advisory_lock_BEFORE_it_looks_at_who_is_eligible_and_leaves_the_director_out()
    {
        var offeringId = Guid.NewGuid();
        var director = Guid.NewGuid();

        await _service.EnrolDepartmentIntoNewOfferingAsync(offeringId, new DateOnly(2026, 12, 15), _department, director, director, CancellationToken.None);

        Received.InOrder(() =>
        {
            _offerings.LockOfferingsAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { offeringId })), Arg.Any<CancellationToken>());
            _auto.ListEligibleStudentIdsAsync(_department, offeringId, director, Arg.Any<CancellationToken>()); // the director is the excluded user
        });
    }

    [Fact]
    public async Task A_new_offering_that_has_already_ended_enrols_nobody_and_takes_no_lock()
    {
        var enrolled = await _service.EnrolDepartmentIntoNewOfferingAsync(
            Guid.NewGuid(), new DateOnly(2026, 2, 28), _department, _actor, _actor, CancellationToken.None);

        enrolled.ShouldBeEmpty();
        await _offerings.DidNotReceiveWithAnyArgs().LockOfferingsAsync(default!, default);
        await _auto.DidNotReceiveWithAnyArgs().ListEligibleStudentIdsAsync(default, default, default, default);
        NothingWasEnrolled();
    }

    [Fact]
    public async Task A_new_offering_that_ends_today_is_still_active()
    {
        var student = Guid.NewGuid();
        var offeringId = Guid.NewGuid();
        _auto.ListEligibleStudentIdsAsync(_department, offeringId, _actor, Arg.Any<CancellationToken>()).Returns(new[] { student });

        var enrolled = await _service.EnrolDepartmentIntoNewOfferingAsync(offeringId, new DateOnly(2026, 3, 1), _department, _actor, _actor, CancellationToken.None);

        enrolled.ShouldBe([student]);
    }

    [Fact]
    public async Task A_new_offering_with_no_eligible_student_enrols_nobody_and_does_not_fail()
    {
        var enrolled = await _service.EnrolDepartmentIntoNewOfferingAsync(
            Guid.NewGuid(), new DateOnly(2026, 12, 15), _department, _actor, _actor, CancellationToken.None);

        enrolled.ShouldBeEmpty();
        NothingWasEnrolled();
    }

    // ---------- triggers b, c, d: one student ----------

    [Fact]
    public async Task A_student_is_enrolled_in_every_free_active_offering_of_the_department_as_the_caller()
    {
        var one = Guid.NewGuid();
        var two = Guid.NewGuid();
        GivenStudent(RoleNames.Student);
        GivenActiveOfferings(new HandoverOffering(one, Guid.NewGuid()), new HandoverOffering(two, Guid.NewGuid()));
        GivenFreeOfferings(one, two);

        var enrolled = await _service.EnrolStudentIntoDepartmentAsync(_student, _department, true, false, _actor, CancellationToken.None);

        enrolled.ShouldBe([one, two]);
        _enrolments.Received(1).AddEnrolment(Arg.Is<Enrolment>(e => e.StudentId == _student && e.OfferingId == one && e.EnrolledBy == _actor && e.Status == EnrolmentStatus.Active));
        _enrolments.Received(1).AddEnrolment(Arg.Is<Enrolment>(e => e.StudentId == _student && e.OfferingId == two && e.EnrolledBy == _actor));
        _audit.Received(2).Add(Arg.Is<AuditEntry>(e =>
            e.Action == AuditActions.StudentAssign && e.UserId == _actor && (string?)e.NewValues!["source"] == DepartmentAutoEnrolment.Source));
    }

    [Fact]
    public async Task The_same_active_definition_as_the_handover_is_used_today_in_UTC()
    {
        GivenStudent(RoleNames.Student);

        await _service.EnrolStudentIntoDepartmentAsync(_student, _department, true, false, _actor, CancellationToken.None);

        await _offerings.Received(1).ListActiveOfferingsAsync(_department, new DateOnly(2026, 3, 1), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Offerings_are_locked_in_sorted_order_before_the_membership_check()
    {
        var low = new Guid("00000000-0000-0000-0000-000000000001");
        var high = new Guid("ffffffff-0000-0000-0000-000000000001");
        GivenStudent(RoleNames.Student);
        GivenActiveOfferings(new HandoverOffering(high, Guid.NewGuid()), new HandoverOffering(low, Guid.NewGuid()));
        GivenFreeOfferings(low);

        await _service.EnrolStudentIntoDepartmentAsync(_student, _department, true, false, _actor, CancellationToken.None);

        Received.InOrder(() =>
        {
            _offerings.LockOfferingsAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { low, high })), Arg.Any<CancellationToken>());
            _auto.ListOfferingsWithoutMembershipAsync(_student, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Only_the_offerings_the_gateway_calls_free_are_enrolled_an_existing_or_withdrawn_row_or_a_staff_row_is_skipped_silently()
    {
        var taken = Guid.NewGuid();
        var free = Guid.NewGuid();
        GivenStudent(RoleNames.Student);
        GivenActiveOfferings(new HandoverOffering(taken, Guid.NewGuid()), new HandoverOffering(free, Guid.NewGuid()));
        GivenFreeOfferings(free); // the gateway drops "taken": an enrolment row of ANY status, or a valid TA / Lecturer / CD row

        var enrolled = await _service.EnrolStudentIntoDepartmentAsync(_student, _department, true, false, _actor, CancellationToken.None);

        enrolled.ShouldBe([free]);
        _enrolments.DidNotReceive().AddEnrolment(Arg.Is<Enrolment>(e => e.OfferingId == taken));
    }

    [Fact]
    public async Task A_person_who_directs_an_offering_of_the_department_is_skipped_for_that_offering()
    {
        var directed = Guid.NewGuid();
        var other = Guid.NewGuid();
        GivenStudent(RoleNames.Student);
        GivenActiveOfferings(new HandoverOffering(directed, _student), new HandoverOffering(other, Guid.NewGuid()));
        GivenFreeOfferings(other);

        var enrolled = await _service.EnrolStudentIntoDepartmentAsync(_student, _department, true, false, _actor, CancellationToken.None);

        enrolled.ShouldBe([other]);
        await _auto.Received(1).ListOfferingsWithoutMembershipAsync(
            _student, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { other })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_inactive_student_is_never_enrolled()
    {
        GivenStudent(RoleNames.Student);
        GivenActiveOfferings(new HandoverOffering(Guid.NewGuid(), Guid.NewGuid()));

        var enrolled = await _service.EnrolStudentIntoDepartmentAsync(_student, _department, false, false, _actor, CancellationToken.None);

        enrolled.ShouldBeEmpty();
        NothingWasEnrolled();
        await _offerings.DidNotReceiveWithAnyArgs().LockOfferingsAsync(default!, default);
    }

    [Fact]
    public async Task A_deleted_person_is_never_enrolled()
    {
        _enrolments.FindTargetAsync(_student, Arg.Any<CancellationToken>()).Returns((StudentTarget?)null); // a deleted user is not found
        GivenActiveOfferings(new HandoverOffering(Guid.NewGuid(), Guid.NewGuid()));

        (await _service.EnrolStudentIntoDepartmentAsync(_student, _department, true, false, _actor, CancellationToken.None)).ShouldBeEmpty();
        NothingWasEnrolled();
    }

    [Theory]
    [InlineData(RoleNames.TA)]
    [InlineData(RoleNames.Lecturer)]
    [InlineData(RoleNames.CourseDirector)]
    [InlineData(RoleNames.Student, RoleNames.StudentsAdmin)]
    [InlineData(RoleNames.Student, RoleNames.SystemAdmin)]
    public async Task A_person_without_student_standing_is_never_enrolled(params string[] roles)
    {
        GivenStudent(roles);
        GivenActiveOfferings(new HandoverOffering(Guid.NewGuid(), Guid.NewGuid()));

        (await _service.EnrolStudentIntoDepartmentAsync(_student, _department, true, false, _actor, CancellationToken.None)).ShouldBeEmpty();
        NothingWasEnrolled();
    }

    [Fact]
    public async Task A_brand_new_student_account_is_enrolled_without_a_role_lookup_because_its_role_row_is_not_saved_yet()
    {
        var offering = Guid.NewGuid();
        GivenActiveOfferings(new HandoverOffering(offering, Guid.NewGuid()));
        GivenFreeOfferings(offering);

        var enrolled = await _service.EnrolStudentIntoDepartmentAsync(_student, _department, true, studentRoleKnown: true, _actor, CancellationToken.None);

        enrolled.ShouldBe([offering]);
        await _enrolments.DidNotReceiveWithAnyArgs().FindTargetAsync(default, default);
    }

    [Fact]
    public async Task A_department_that_no_longer_exists_enrols_nobody()
    {
        _offerings.DepartmentExistsAsync(_department, Arg.Any<CancellationToken>()).Returns(false);
        GivenStudent(RoleNames.Student);
        GivenActiveOfferings(new HandoverOffering(Guid.NewGuid(), Guid.NewGuid()));

        (await _service.EnrolStudentIntoDepartmentAsync(_student, _department, true, false, _actor, CancellationToken.None)).ShouldBeEmpty();
        NothingWasEnrolled();
    }

    [Fact]
    public async Task A_department_with_no_active_offerings_enrols_nobody_and_takes_no_lock()
    {
        GivenStudent(RoleNames.Student);
        GivenActiveOfferings();

        (await _service.EnrolStudentIntoDepartmentAsync(_student, _department, true, false, _actor, CancellationToken.None)).ShouldBeEmpty();
        await _offerings.DidNotReceiveWithAnyArgs().LockOfferingsAsync(default!, default);
        NothingWasEnrolled();
    }
}
