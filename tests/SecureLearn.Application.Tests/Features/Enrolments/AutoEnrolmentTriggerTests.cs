using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Admin;
using SecureLearn.Application.Features.Courses;
using SecureLearn.Application.Features.Enrolments;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Tests.Features.Enrolments;

/// <summary>
/// D109: each of the four triggers (offering created, student created with a department, department changed, student
/// reactivated) calls the one auto-enrolment service, in its transaction, and the cases that must NOT trigger do not.
/// The service itself (who is enrolled, what is skipped) is covered by <see cref="DepartmentAutoEnrolmentTests"/>.
/// </summary>
public sealed class AutoEnrolmentTriggerTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly IAdminAccountGateway _accounts = Substitute.For<IAdminAccountGateway>();
    private readonly ISessionGateway _sessions = Substitute.For<ISessionGateway>();
    private readonly ICourseDirectorGateway _courses = Substitute.For<ICourseDirectorGateway>();
    private readonly IAutoEnrolmentGateway _auto = Substitute.For<IAutoEnrolmentGateway>();
    private readonly IOfferingHandoverGateway _offerings = Substitute.For<IOfferingHandoverGateway>();
    private readonly IEnrolmentGateway _enrolments = Substitute.For<IEnrolmentGateway>();
    private readonly IAuditLogger _audit = Substitute.For<IAuditLogger>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly IUnitOfWorkTransaction _transaction = Substitute.For<IUnitOfWorkTransaction>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IClock _clock = Substitute.For<IClock>();
    private readonly Guid _actor = Guid.NewGuid();
    private readonly Guid _student = Guid.NewGuid();
    private readonly Guid _department = Guid.NewGuid();
    private readonly Guid _oldDepartment = Guid.NewGuid();
    private readonly Guid _offering = Guid.NewGuid();
    private readonly AdminUserService _users;
    private readonly CourseService _courseService;

    public AutoEnrolmentTriggerTests()
    {
        _currentUser.UserId.Returns(_actor);
        _clock.UtcNow.Returns(Now);
        _unitOfWork.BeginTransactionAsync(Arg.Any<CancellationToken>()).Returns(_transaction);
        _unitOfWork.TrySaveChangesAsync(Arg.Any<CancellationToken>()).Returns(true);
        _offerings.DepartmentExistsAsync(_department, Arg.Any<CancellationToken>()).Returns(true);
        _offerings.ListActiveOfferingsAsync(_department, Arg.Any<DateOnly>(), Arg.Any<CancellationToken>())
            .Returns(new[] { new HandoverOffering(_offering, Guid.NewGuid()) });
        _auto.ListOfferingsWithoutMembershipAsync(_student, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(new[] { _offering });
        _accounts.UpdateProfileAsync(_student, Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns(Result.Ok());
        _accounts.GetAsync(_student, Arg.Any<CancellationToken>()).Returns(Dto());

        var autoEnrolment = new DepartmentAutoEnrolment(_auto, _offerings, _enrolments, _audit, _clock);
        _users = new AdminUserService(
            _accounts, _sessions, _audit, _unitOfWork, _currentUser, _clock,
            new DirectorHandover(_accounts, _offerings, _audit, _clock), autoEnrolment);
        _courseService = new CourseService(_courses, _audit, _unitOfWork, _currentUser, autoEnrolment);
    }

    private AdminUserDto Dto() => new(_student, "s@example.edu", "Some Student", null, null, true, false, false, DateTimeOffset.UnixEpoch, []);

    private void GivenAccount(Guid? department, bool isActive, params string[] roles)
    {
        _accounts.FindAsync(_student, Arg.Any<CancellationToken>()).Returns(new AdminAccountState(_student, "s@example.edu", "Some Student", null, department, isActive));
        _accounts.IsStudentAccountAsync(_student, Arg.Any<CancellationToken>()).Returns(roles.Contains(RoleNames.Student));
        _enrolments.FindTargetAsync(_student, Arg.Any<CancellationToken>()).Returns(
            new StudentTarget(_student, "Some Student", null, isActive, new HashSet<string>(roles, StringComparer.Ordinal)));
    }

    private void GivenCreateWillSucceed(Guid newId)
    {
        _accounts.CreateAsync(Arg.Any<NewAccount>(), _actor, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Result<CreatedAccount>.Ok(new CreatedAccount(newId, "Tx9#kPqm4Zr&Wn2v")));
        _accounts.GetAsync(newId, Arg.Any<CancellationToken>()).Returns(Dto());
        _auto.ListOfferingsWithoutMembershipAsync(newId, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>()).Returns(new[] { _offering });
    }

    private void NothingWasEnrolled() => _enrolments.DidNotReceiveWithAnyArgs().AddEnrolment(default!);

    // ---------- a) offering created ----------

    private void GivenACourse(out Guid courseId, Guid? courseDepartment = null)
    {
        var id = courseId = Guid.NewGuid();
        _courses.IsActiveCourseDirectorAsync(_actor, Arg.Any<CancellationToken>()).Returns(true);
        _courses.FindUserDepartmentAsync(_actor, Arg.Any<CancellationToken>()).Returns(_department);
        _courses.DepartmentExistsAsync(_department, Arg.Any<CancellationToken>()).Returns(true);
        _courses.AddOfferingDirectorRoleAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        _courses.FindCourseAsync(id, Arg.Any<CancellationToken>()).Returns(new CourseRef(id, courseDepartment ?? _department, "CS101", "Intro"));
    }

    [Fact]
    public async Task Trigger_a_creating_an_offering_enrols_the_departments_students_in_the_same_transaction_as_the_director()
    {
        GivenACourse(out var courseId);
        var enrolled = Guid.NewGuid();
        _auto.ListEligibleStudentIdsAsync(_department, Arg.Any<Guid>(), _actor, Arg.Any<CancellationToken>()).Returns(new[] { enrolled });

        var result = await _courseService.CreateOfferingAsync(courseId, new CreateOfferingRequest("2026/27", "Semester 1"), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _enrolments.Received(1).AddEnrolment(Arg.Is<Enrolment>(e =>
            e.StudentId == enrolled && e.OfferingId == result.Value!.Id && e.EnrolledBy == _actor));
        await _auto.Received(1).ListEligibleStudentIdsAsync(_department, result.Value!.Id, _actor, Arg.Any<CancellationToken>());
        Received.InOrder(() =>
        {
            _unitOfWork.BeginTransactionAsync(Arg.Any<CancellationToken>());
            _unitOfWork.TrySaveChangesAsync(Arg.Any<CancellationToken>());
            _transaction.CommitAsync(Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Trigger_a_uses_the_COURSES_department_not_the_creators()
    {
        // The director's profile department equals the course's department (D104), so the course's department is what is passed on.
        GivenACourse(out var courseId, _department);

        await _courseService.CreateOfferingAsync(courseId, new CreateOfferingRequest("2026/27", "Semester 1"), CancellationToken.None);

        await _auto.Received(1).ListEligibleStudentIdsAsync(_department, Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Trigger_a_a_refused_offering_enrols_nothing_and_never_commits()
    {
        GivenACourse(out var courseId);
        _courses.OfferingExistsAsync(courseId, "2026/27", "Semester 1", Arg.Any<CancellationToken>()).Returns(true);

        var result = await _courseService.CreateOfferingAsync(courseId, new CreateOfferingRequest("2026/27", "Semester 1"), CancellationToken.None);

        result.Error!.Code.ShouldBe("offering.exists");
        NothingWasEnrolled();
        await _transaction.DidNotReceiveWithAnyArgs().CommitAsync(default);
    }

    [Fact]
    public async Task Trigger_a_a_lost_race_on_save_rolls_back_the_enrolments_too()
    {
        GivenACourse(out var courseId);
        _unitOfWork.TrySaveChangesAsync(Arg.Any<CancellationToken>()).Returns(false);

        var result = await _courseService.CreateOfferingAsync(courseId, new CreateOfferingRequest("2026/27", "Semester 1"), CancellationToken.None);

        result.Error!.Code.ShouldBe("offering.exists");
        await _transaction.DidNotReceiveWithAnyArgs().CommitAsync(default); // disposing the transaction without a commit rolls everything back
    }

    // ---------- b) student created with a department ----------

    [Fact]
    public async Task Trigger_b_system_admin_creating_a_student_with_a_department_enrols_it_before_the_single_save()
    {
        var newId = Guid.NewGuid();
        GivenCreateWillSucceed(newId);

        var result = await _users.CreateAsync(new CreateUserRequest("n@example.edu", "New Student", null, _department, RoleNames.Student), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _enrolments.Received(1).AddEnrolment(Arg.Is<Enrolment>(e => e.StudentId == newId && e.OfferingId == _offering && e.EnrolledBy == _actor));
        Received.InOrder(() =>
        {
            _enrolments.AddEnrolment(Arg.Any<Enrolment>());
            _unitOfWork.SaveChangesAsync(Arg.Any<CancellationToken>());
            _transaction.CommitAsync(Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Trigger_b_students_admin_creating_a_student_account_with_a_department_enrols_it()
    {
        var newId = Guid.NewGuid();
        GivenCreateWillSucceed(newId);

        var result = await _users.CreateStudentAccountAsync(new CreateStudentAccountRequest("n@example.edu", "New Student", null, _department), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _enrolments.Received(1).AddEnrolment(Arg.Is<Enrolment>(e => e.StudentId == newId && e.EnrolledBy == _actor));
    }

    [Fact]
    public async Task Trigger_b_a_student_without_a_department_is_not_enrolled()
    {
        GivenCreateWillSucceed(Guid.NewGuid());

        (await _users.CreateAsync(new CreateUserRequest("n@example.edu", "New Student", null, null, RoleNames.Student), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        (await _users.CreateStudentAccountAsync(new CreateStudentAccountRequest("m@example.edu", "New Student", null, null), CancellationToken.None)).IsSuccess.ShouldBeTrue();

        NothingWasEnrolled();
    }

    [Theory]
    [InlineData(RoleNames.TA)]
    [InlineData(RoleNames.Lecturer)]
    public async Task Trigger_b_staff_accounts_with_a_department_are_not_enrolled(string role)
    {
        GivenCreateWillSucceed(Guid.NewGuid());

        (await _users.CreateAsync(new CreateUserRequest("n@example.edu", "New Staff", null, _department, role), CancellationToken.None)).IsSuccess.ShouldBeTrue();

        NothingWasEnrolled();
    }

    [Fact]
    public async Task Trigger_b_a_failed_account_creation_enrols_nobody()
    {
        _accounts.CreateAsync(Arg.Any<NewAccount>(), _actor, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Result<CreatedAccount>.Fail(Errors.Conflict("user.email_taken", "taken")));

        var result = await _users.CreateAsync(new CreateUserRequest("n@example.edu", "New Student", null, _department, RoleNames.Student), CancellationToken.None);

        result.IsSuccess.ShouldBeFalse();
        NothingWasEnrolled();
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    // ---------- c) department changed ----------

    [Fact]
    public async Task Trigger_c_changing_a_students_department_enrols_it_in_the_NEW_departments_offerings_as_the_admin()
    {
        GivenAccount(_oldDepartment, true, RoleNames.Student);

        var result = await _users.UpdateAsync(_student, new UpdateUserRequest(null, null, _department, null), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _enrolments.Received(1).AddEnrolment(Arg.Is<Enrolment>(e => e.StudentId == _student && e.OfferingId == _offering && e.EnrolledBy == _actor));
        await _offerings.DidNotReceive().ListActiveOfferingsAsync(_oldDepartment, Arg.Any<DateOnly>(), Arg.Any<CancellationToken>()); // the old department is not looked at: nothing is withdrawn
    }

    [Fact]
    public async Task Trigger_c_students_admin_changing_a_students_department_enrols_it_too()
    {
        GivenAccount(_oldDepartment, true, RoleNames.Student);

        var result = await _users.UpdateStudentAccountAsync(_student, new UpdateUserRequest(null, null, _department, null), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _enrolments.Received(1).AddEnrolment(Arg.Is<Enrolment>(e => e.StudentId == _student && e.EnrolledBy == _actor));
    }

    [Fact]
    public async Task Trigger_c_the_first_department_of_a_student_who_had_none_enrols_it()
    {
        GivenAccount(null, true, RoleNames.Student);

        (await _users.UpdateAsync(_student, new UpdateUserRequest(null, null, _department, null), CancellationToken.None)).IsSuccess.ShouldBeTrue();

        _enrolments.Received(1).AddEnrolment(Arg.Is<Enrolment>(e => e.StudentId == _student));
    }

    [Fact]
    public async Task Trigger_c_never_withdraws_or_changes_an_existing_enrolment()
    {
        GivenAccount(_oldDepartment, true, RoleNames.Student);

        await _users.UpdateAsync(_student, new UpdateUserRequest(null, null, _department, null), CancellationToken.None);

        await _enrolments.DidNotReceiveWithAnyArgs().FindEnrolmentAsync(default, default);
        _audit.DidNotReceive().Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.EnrolmentUpdate));
    }

    [Fact]
    public async Task Trigger_c_a_non_student_changing_department_is_not_enrolled()
    {
        GivenAccount(_oldDepartment, true, RoleNames.TA);

        (await _users.UpdateAsync(_student, new UpdateUserRequest(null, null, _department, null), CancellationToken.None)).IsSuccess.ShouldBeTrue();

        NothingWasEnrolled();
    }

    [Fact]
    public async Task Trigger_c_a_patch_that_does_not_change_the_department_or_the_active_flag_enrols_nobody()
    {
        GivenAccount(_department, true, RoleNames.Student);

        (await _users.UpdateAsync(_student, new UpdateUserRequest("Renamed Student", null, null, null), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        (await _users.UpdateAsync(_student, new UpdateUserRequest(null, null, _department, true), CancellationToken.None)).IsSuccess.ShouldBeTrue(); // same values

        NothingWasEnrolled();
    }

    // ---------- d) reactivation ----------

    [Fact]
    public async Task Trigger_d_reactivating_a_student_enrols_it_in_its_departments_free_offerings()
    {
        GivenAccount(_department, false, RoleNames.Student);

        var result = await _users.UpdateAsync(_student, new UpdateUserRequest(null, null, null, true), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _enrolments.Received(1).AddEnrolment(Arg.Is<Enrolment>(e => e.StudentId == _student && e.OfferingId == _offering && e.EnrolledBy == _actor));
    }

    [Fact]
    public async Task Trigger_d_students_admin_reactivating_enrols_too_and_a_student_without_a_department_enrols_nowhere()
    {
        GivenAccount(_department, false, RoleNames.Student);
        (await _users.UpdateStudentAccountAsync(_student, new UpdateUserRequest(null, null, null, true), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        _enrolments.Received(1).AddEnrolment(Arg.Any<Enrolment>());
        _enrolments.ClearReceivedCalls();

        GivenAccount(null, false, RoleNames.Student);
        (await _users.UpdateStudentAccountAsync(_student, new UpdateUserRequest(null, null, null, true), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        NothingWasEnrolled();
    }

    [Fact]
    public async Task Trigger_d_deactivating_a_student_enrols_nobody()
    {
        GivenAccount(_department, true, RoleNames.Student);

        (await _users.UpdateAsync(_student, new UpdateUserRequest(null, null, null, false), CancellationToken.None)).IsSuccess.ShouldBeTrue();

        NothingWasEnrolled();
    }

    [Fact]
    public async Task Trigger_c_and_d_in_one_patch_enrol_once_and_a_still_inactive_account_is_not_enrolled()
    {
        GivenAccount(_oldDepartment, false, RoleNames.Student);
        (await _users.UpdateAsync(_student, new UpdateUserRequest(null, null, _department, true), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        _enrolments.Received(1).AddEnrolment(Arg.Any<Enrolment>());
        _enrolments.ClearReceivedCalls();

        // A deactivated student whose department changes stays unenrolled until it is reactivated.
        GivenAccount(_oldDepartment, false, RoleNames.Student);
        (await _users.UpdateAsync(_student, new UpdateUserRequest(null, null, _department, null), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        NothingWasEnrolled();
    }
}
