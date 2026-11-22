using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Courses;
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
    private readonly Guid _director = Guid.NewGuid();
    private readonly Guid _department = Guid.NewGuid();
    private readonly CourseService _service;

    public CourseServiceTests()
    {
        _currentUser.UserId.Returns(_director);
        _gateway.IsActiveCourseDirectorAsync(_director, Arg.Any<CancellationToken>()).Returns(true);
        _gateway.DepartmentExistsAsync(_department, Arg.Any<CancellationToken>()).Returns(true);
        _gateway.AddOfferingDirectorRoleAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        _unitOfWork.TrySaveChangesAsync(Arg.Any<CancellationToken>()).Returns(true);
        _service = new CourseService(_gateway, _audit, _unitOfWork, _currentUser);
    }

    private CreateCourseRequest Request(string code = "cs101") => new(code, "Intro", 10, null, _department, null);

    private static CreateOfferingRequest OfferingRequest() => new("2025/26", "Term 1", new DateOnly(2025, 9, 1), new DateOnly(2026, 1, 31));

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
    public async Task Only_the_creator_of_a_course_may_add_offerings_anyone_else_gets_not_found()
    {
        var courseId = Guid.NewGuid();
        _gateway.FindCourseAsync(courseId, Arg.Any<CancellationToken>()).Returns(new CourseRef(courseId, Guid.NewGuid(), "CS101", "Intro"));

        var result = await _service.CreateOfferingAsync(courseId, OfferingRequest(), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.NotFound);
        _gateway.DidNotReceiveWithAnyArgs().AddOffering(default!);
    }

    [Fact]
    public async Task Creating_an_offering_makes_the_caller_its_director_and_adds_the_link_row_with_both_audit_rows()
    {
        var courseId = Guid.NewGuid();
        _gateway.FindCourseAsync(courseId, Arg.Any<CancellationToken>()).Returns(new CourseRef(courseId, _director, "CS101", "Intro"));

        var result = await _service.CreateOfferingAsync(courseId, OfferingRequest(), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _gateway.Received(1).AddOffering(Arg.Is<CourseOffering>(o => o.CourseDirectorId == _director && o.CourseId == courseId));
        await _gateway.Received(1).AddOfferingDirectorRoleAsync(_director, result.Value!.Id, _director, Arg.Any<CancellationToken>());
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.OfferingCreate));
        _audit.Received(1).Add(Arg.Is<AuditEntry>(e => e.Action == AuditActions.RoleAssign));
        await _unitOfWork.Received(1).TrySaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_duplicate_offering_is_a_conflict()
    {
        var courseId = Guid.NewGuid();
        _gateway.FindCourseAsync(courseId, Arg.Any<CancellationToken>()).Returns(new CourseRef(courseId, _director, "CS101", "Intro"));
        _gateway.OfferingExistsAsync(courseId, "2025/26", "Term 1", Arg.Any<CancellationToken>()).Returns(true);

        var result = await _service.CreateOfferingAsync(courseId, OfferingRequest(), CancellationToken.None);

        result.Error!.Code.ShouldBe("offering.exists");
        _gateway.DidNotReceiveWithAnyArgs().AddOffering(default!);
    }
}
