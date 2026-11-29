using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Courses;
using SecureLearn.Application.Features.Enrolments;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Tests.Features.Courses;

/// <summary>The S7 course and offering rules at service level with fake ports (HTTP behaviour: integration tests).</summary>
public sealed class CourseServiceTests
{
    private readonly ICourseDirectorGateway _gateway = Substitute.For<ICourseDirectorGateway>();
    private readonly IAuditLogger _audit = Substitute.For<IAuditLogger>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IAutoEnrolmentGateway _autoGateway = Substitute.For<IAutoEnrolmentGateway>();
    private readonly IOfferingHandoverGateway _handover = Substitute.For<IOfferingHandoverGateway>();
    private readonly IEnrolmentGateway _enrolments = Substitute.For<IEnrolmentGateway>();
    private readonly IUnitOfWorkTransaction _transaction = Substitute.For<IUnitOfWorkTransaction>();
    private readonly IClock _clock = Substitute.For<IClock>();
    private readonly Guid _director = Guid.NewGuid();
    private readonly Guid _department = Guid.NewGuid();
    private readonly CourseService _service;

    public CourseServiceTests()
    {
        _currentUser.UserId.Returns(_director);
        _gateway.IsActiveCourseDirectorAsync(_director, Arg.Any<CancellationToken>()).Returns(true);
        _gateway.FindUserDepartmentAsync(_director, Arg.Any<CancellationToken>()).Returns(_department);
        _gateway.DepartmentExistsAsync(_department, Arg.Any<CancellationToken>()).Returns(true);
        _gateway.AddOfferingDirectorRoleAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        _unitOfWork.TrySaveChangesAsync(Arg.Any<CancellationToken>()).Returns(true);
        _clock.UtcNow.Returns(new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero));
        _unitOfWork.BeginTransactionAsync(Arg.Any<CancellationToken>()).Returns(_transaction);
        _service = new CourseService(
            _gateway, _audit, _unitOfWork, _currentUser,
            new DepartmentAutoEnrolment(_autoGateway, _handover, _enrolments, _audit, _clock));
    }

    private CreateCourseRequest Request(string code = "cs101") => new(code, "Intro", 10, null, null);

    private static CreateOfferingRequest OfferingRequest() => new("2025/26", "Semester 1");

    [Fact]
    public async Task A_caller_without_a_valid_global_director_role_is_refused_before_anything_is_looked_up()
    {
        _gateway.IsActiveCourseDirectorAsync(_director, Arg.Any<CancellationToken>()).Returns(false);

        var course = await _service.CreateCourseAsync(Request(), CancellationToken.None);
        var offering = await _service.CreateOfferingAsync(Guid.NewGuid(), OfferingRequest(), CancellationToken.None);

        course.Error!.Kind.ShouldBe(ErrorKind.Forbidden);
        offering.Error!.Kind.ShouldBe(ErrorKind.Forbidden);
        _gateway.DidNotReceiveWithAnyArgs().AddCourse(default!);
        _gateway.DidNotReceiveWithAnyArgs().AddOffering(default!);
        await _unitOfWork.DidNotReceiveWithAnyArgs().TrySaveChangesAsync(default);
    }

    [Fact]
    public async Task Creating_a_course_stores_it_for_the_caller_with_an_upper_case_code_and_one_audit_row()
    {
        var result = await _service.CreateCourseAsync(Request("cs101"), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value!.Code.ShouldBe("CS101");
        _gateway.Received(1).AddCourse(Arg.Is<Course>(c => c.CreatedBy == _director && c.Code == "CS101"));
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.CourseCreate && e.UserId == _director));
        await _unitOfWork.Received(1).TrySaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_course_takes_the_directors_own_profile_department()
    {
        var result = await _service.CreateCourseAsync(Request(), CancellationToken.None);

        result.Value!.DepartmentId.ShouldBe(_department);
        _gateway.Received(1).AddCourse(Arg.Is<Course>(c => c.DepartmentId == _department));
    }

    [Fact]
    public async Task A_director_without_a_department_gets_422_and_nothing_is_stored()
    {
        _gateway.FindUserDepartmentAsync(_director, Arg.Any<CancellationToken>()).Returns((Guid?)null);

        var result = await _service.CreateCourseAsync(Request(), CancellationToken.None);

        result.Error!.Code.ShouldBe("course_director.no_department");
        result.Error.Kind.ShouldBe(ErrorKind.Unprocessable);
        _gateway.DidNotReceiveWithAnyArgs().AddCourse(default!);
        await _unitOfWork.DidNotReceiveWithAnyArgs().TrySaveChangesAsync(default);
    }

    [Fact]
    public async Task A_profile_department_that_no_longer_exists_counts_as_no_department()
    {
        _gateway.DepartmentExistsAsync(_department, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.CreateCourseAsync(Request(), CancellationToken.None);

        result.Error!.Code.ShouldBe("course_director.no_department");
    }

    [Fact]
    public async Task A_taken_code_or_a_save_that_hits_the_unique_index_is_a_conflict_and_nothing_is_audited_as_done()
    {
        _gateway.CourseCodeExistsAsync("CS101", Arg.Any<CancellationToken>()).Returns(true);
        var first = await _service.CreateCourseAsync(Request(), CancellationToken.None);
        first.Error!.Code.ShouldBe("course.code_taken");
        await _unitOfWork.DidNotReceiveWithAnyArgs().TrySaveChangesAsync(default);

        _gateway.CourseCodeExistsAsync("CS101", Arg.Any<CancellationToken>()).Returns(false);
        _unitOfWork.TrySaveChangesAsync(Arg.Any<CancellationToken>()).Returns(false); // the race: the index said no
        var second = await _service.CreateCourseAsync(Request(), CancellationToken.None);
        second.Error!.Kind.ShouldBe(ErrorKind.Conflict);
    }

    [Fact]
    public async Task A_programme_of_another_department_is_a_validation_error()
    {
        var programme = Guid.NewGuid();
        _gateway.FindProgrammeDepartmentAsync(programme, Arg.Any<CancellationToken>()).Returns(Guid.NewGuid());

        var result = await _service.CreateCourseAsync(Request() with { ProgrammeId = programme }, CancellationToken.None);

        result.Error!.Code.ShouldBe("programme.department_mismatch");
        result.Error.Kind.ShouldBe(ErrorKind.Validation);
    }

    [Fact]
    public async Task A_course_of_another_department_is_not_found()
    {
        var courseId = Guid.NewGuid();
        _gateway.FindCourseAsync(courseId, Arg.Any<CancellationToken>()).Returns(new CourseRef(courseId, Guid.NewGuid(), "CS101", "Intro"));

        var result = await _service.CreateOfferingAsync(courseId, OfferingRequest(), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.NotFound);
        result.Error.Code.ShouldBe("course.not_found");
        _gateway.DidNotReceiveWithAnyArgs().AddOffering(default!);
        await _unitOfWork.DidNotReceiveWithAnyArgs().TrySaveChangesAsync(default);
    }

    [Fact]
    public async Task A_director_of_the_same_department_who_did_not_create_the_course_may_add_an_offering_and_becomes_its_director()
    {
        var courseId = Guid.NewGuid();
        // The course department is the caller's department; nothing in the course says the caller created it (D104).
        _gateway.FindCourseAsync(courseId, Arg.Any<CancellationToken>()).Returns(new CourseRef(courseId, _department, "CS101", "Intro"));

        var result = await _service.CreateOfferingAsync(courseId, OfferingRequest(), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _gateway.Received(1).AddOffering(Arg.Is<CourseOffering>(o => o.CourseDirectorId == _director && o.CourseId == courseId));
        await _gateway.Received(1).AddOfferingDirectorRoleAsync(_director, result.Value!.Id, _director, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_director_without_a_department_gets_not_found_when_adding_an_offering()
    {
        var courseId = Guid.NewGuid();
        _gateway.FindCourseAsync(courseId, Arg.Any<CancellationToken>()).Returns(new CourseRef(courseId, _department, "CS101", "Intro"));
        _gateway.FindUserDepartmentAsync(_director, Arg.Any<CancellationToken>()).Returns((Guid?)null);

        var result = await _service.CreateOfferingAsync(courseId, OfferingRequest(), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.NotFound);
        result.Error.Code.ShouldBe("course.not_found");
        _gateway.DidNotReceiveWithAnyArgs().AddOffering(default!);
    }

    [Fact]
    public async Task A_soft_deleted_profile_department_gets_not_found_when_adding_an_offering()
    {
        var courseId = Guid.NewGuid();
        _gateway.FindCourseAsync(courseId, Arg.Any<CancellationToken>()).Returns(new CourseRef(courseId, _department, "CS101", "Intro"));
        _gateway.DepartmentExistsAsync(_department, Arg.Any<CancellationToken>()).Returns(false);

        var result = await _service.CreateOfferingAsync(courseId, OfferingRequest(), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.NotFound);
        result.Error.Code.ShouldBe("course.not_found");
        _gateway.DidNotReceiveWithAnyArgs().AddOffering(default!);
    }

    [Fact]
    public async Task A_missing_or_deleted_course_is_not_found()
    {
        var result = await _service.CreateOfferingAsync(Guid.NewGuid(), OfferingRequest(), CancellationToken.None); // FindCourseAsync returns null

        result.Error!.Kind.ShouldBe(ErrorKind.NotFound);
        result.Error.Code.ShouldBe("course.not_found");
        _gateway.DidNotReceiveWithAnyArgs().AddOffering(default!);
    }

    [Fact]
    public async Task Creating_an_offering_makes_the_caller_its_director_and_adds_the_link_row_with_both_audit_rows()
    {
        var courseId = Guid.NewGuid();
        _gateway.FindCourseAsync(courseId, Arg.Any<CancellationToken>()).Returns(new CourseRef(courseId, _department, "CS101", "Intro"));

        var result = await _service.CreateOfferingAsync(courseId, OfferingRequest(), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _gateway.Received(1).AddOffering(Arg.Is<CourseOffering>(o => o.CourseDirectorId == _director && o.CourseId == courseId));
        result.Value!.StartDate.ShouldBe(new DateOnly(2025, 9, 15)); // calculated from "2025/26" + "Semester 1"
        result.Value.EndDate.ShouldBe(new DateOnly(2025, 12, 15));
        result.Value.PassingGrade.ShouldBe(50m);
        result.Value.WeekCount.ShouldBe(12);
        result.Value.Weeks.Count.ShouldBe(12);
        await _gateway.Received(1).AddOfferingDirectorRoleAsync(_director, result.Value!.Id, _director, Arg.Any<CancellationToken>());
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.OfferingCreate));
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.RoleAssign));
        await _unitOfWork.Received(1).TrySaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_duplicate_offering_is_a_conflict()
    {
        var courseId = Guid.NewGuid();
        _gateway.FindCourseAsync(courseId, Arg.Any<CancellationToken>()).Returns(new CourseRef(courseId, _department, "CS101", "Intro"));
        _gateway.OfferingExistsAsync(courseId, "2025/26", "Semester 1", Arg.Any<CancellationToken>()).Returns(true);

        var result = await _service.CreateOfferingAsync(courseId, OfferingRequest(), CancellationToken.None);

        result.Error!.Code.ShouldBe("offering.exists");
        _gateway.DidNotReceiveWithAnyArgs().AddOffering(default!);
    }

    [Fact]
    public async Task An_offering_can_be_created_with_its_own_passing_grade()
    {
        var courseId = Guid.NewGuid();
        _gateway.FindCourseAsync(courseId, Arg.Any<CancellationToken>()).Returns(new CourseRef(courseId, _department, "CS101", "Intro"));

        var result = await _service.CreateOfferingAsync(courseId, new CreateOfferingRequest("2025/26", "Semester 2", 65m), CancellationToken.None);

        result.Value!.PassingGrade.ShouldBe(65m);
        result.Value.StartDate.ShouldBe(new DateOnly(2026, 1, 15));
        result.Value.EndDate.ShouldBe(new DateOnly(2026, 4, 15));
    }

    // ---------- passing grade ----------

    private (CourseOffering Offering, Guid CourseId) DirectedOffering(Guid? director = null)
    {
        var courseId = Guid.NewGuid();
        var offering = CourseOffering.Create(courseId, director ?? _director, "2025/26", "Semester 1");
        _gateway.FindOfferingForUpdateAsync(offering.Id, Arg.Any<CancellationToken>()).Returns(offering);
        _gateway.FindCourseAsync(courseId, Arg.Any<CancellationToken>()).Returns(new CourseRef(courseId, _department, "CS101", "Intro"));
        return (offering, courseId);
    }

    [Fact]
    public async Task Changing_the_passing_grade_stores_it_with_one_audit_row_holding_the_old_and_new_value()
    {
        var (offering, _) = DirectedOffering();

        var result = await _service.ChangePassingGradeAsync(offering.Id, new UpdatePassingGradeRequest(70m), CancellationToken.None);

        result.Value!.PassingGrade.ShouldBe(70m);
        offering.PassingGrade.ShouldBe(70m);
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e =>
            e.Action == AuditActions.OfferingPassingGradeChange && e.UserId == _director
            && (decimal)e.NewValues!["passingGrade"]! == 70m && (decimal)e.OldValues!["passingGrade"]! == 50m));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_passing_grade_of_an_offering_someone_else_directs_is_not_found_and_unchanged()
    {
        var (offering, _) = DirectedOffering(Guid.NewGuid());

        var result = await _service.ChangePassingGradeAsync(offering.Id, new UpdatePassingGradeRequest(70m), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.NotFound);
        offering.PassingGrade.ShouldBe(50m);
        _audit.DidNotReceiveWithAnyArgs().Add(default!);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Fact]
    public async Task An_unknown_offering_is_not_found_when_changing_the_passing_grade()
    {
        var result = await _service.ChangePassingGradeAsync(Guid.NewGuid(), new UpdatePassingGradeRequest(70m), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.NotFound);
    }
}
