using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Gradebook;
using SecureLearn.Domain.Enums;

namespace SecureLearn.Application.Tests.Features.Gradebook;

/// <summary>The gradebook use case with fake ports: who sees drafts, paging, not found. The real queries: integration tests.</summary>
public sealed class GradebookServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly IGradebookGateway _gateway = Substitute.For<IGradebookGateway>();
    private readonly ICourseAccessService _access = Substitute.For<ICourseAccessService>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IClock _clock = Substitute.For<IClock>();
    private readonly Guid _user = Guid.NewGuid();
    private readonly Guid _offering = Guid.NewGuid();
    private readonly GradebookAssignmentDto _assignment = new(Guid.NewGuid(), "Essay", 100m, true, 100m, Now.AddDays(-1));
    private readonly GradebookStudent _student = new(Guid.NewGuid(), "Ada Lovelace");
    private readonly GradebookService _service;

    public GradebookServiceTests()
    {
        _currentUser.UserId.Returns(_user);
        _clock.UtcNow.Returns(Now);
        _service = new GradebookService(_gateway, _access, _currentUser, _clock);
    }

    private void CallerCanGrade(bool canGrade) =>
        _access.CheckAsync(_user, _offering, CourseAction.AssignGrade, Arg.Any<CancellationToken>())
            .Returns(canGrade ? CourseAccessDecision.Allowed : CourseAccessDecision.Forbidden);

    private void GatewayReturns(params GradebookSubmissionMark[] marks) =>
        _gateway.GetAsync(_offering, Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new GradebookData(50m, [_assignment], new PagedResult<GradebookStudent>([_student], 1, 25, 1), marks));

    [Fact]
    public async Task Not_signed_in_is_unauthorized_and_nothing_is_read()
    {
        _currentUser.UserId.Returns((Guid?)null);

        var result = await _service.GetAsync(_offering, new PageQuery(), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Unauthorized);
        await _gateway.DidNotReceiveWithAnyArgs().GetAsync(default, default, default, default, default);
    }

    [Fact]
    public async Task A_missing_offering_is_404()
    {
        CallerCanGrade(true);
        _gateway.GetAsync(_offering, Arg.Any<bool>(), 1, 25, Arg.Any<CancellationToken>()).Returns((GradebookData?)null);

        var result = await _service.GetAsync(_offering, new PageQuery(1, 25), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.NotFound);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Drafts_are_requested_only_for_a_caller_who_may_grade_on_this_offering(bool canGrade)
    {
        CallerCanGrade(canGrade);
        GatewayReturns();

        await _service.GetAsync(_offering, new PageQuery(), CancellationToken.None);

        await _gateway.Received(1).GetAsync(_offering, canGrade, 1, 20, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Staff_get_a_draft_cell_and_a_provisional_overall()
    {
        CallerCanGrade(true);
        GatewayReturns(new GradebookSubmissionMark(_assignment.Id, _student.StudentId, 1, GradeStatus.Draft, 80m));

        var row = (await _service.GetAsync(_offering, new PageQuery(), CancellationToken.None)).Value!.Students.Items.Single();

        row.Cells.Single().State.ShouldBe(GradebookCellState.Draft);
        row.OverallPercent.ShouldBe(80m);
        row.IsProvisional.ShouldBeTrue();
        row.Result.ShouldBe(GradebookResult.Pass);
    }

    [Fact]
    public async Task The_director_never_gets_a_draft_even_if_the_gateway_returned_one()
    {
        CallerCanGrade(false);
        GatewayReturns(new GradebookSubmissionMark(_assignment.Id, _student.StudentId, 1, GradeStatus.Draft, 80m));

        var row = (await _service.GetAsync(_offering, new PageQuery(), CancellationToken.None)).Value!.Students.Items.Single();

        row.Cells.Single().State.ShouldBe(GradebookCellState.AwaitingGrade);
        row.Cells.Single().Mark.ShouldBeNull();
        row.OverallPercent.ShouldBeNull();
        row.Result.ShouldBeNull();
    }

    [Fact]
    public async Task Marks_are_matched_to_their_own_student_and_the_offering_data_is_passed_through()
    {
        CallerCanGrade(true);
        var other = new GradebookStudent(Guid.NewGuid(), "Grace Hopper");
        _gateway.GetAsync(_offering, true, 2, 2, Arg.Any<CancellationToken>()).Returns(new GradebookData(
            60m, [_assignment], new PagedResult<GradebookStudent>([_student, other], 2, 2, 5),
            [new GradebookSubmissionMark(_assignment.Id, other.StudentId, 1, GradeStatus.Published, 90m)]));

        var dto = (await _service.GetAsync(_offering, new PageQuery(2, 2), CancellationToken.None)).Value!;

        dto.OfferingId.ShouldBe(_offering);
        dto.PassingGrade.ShouldBe(60m);
        dto.Students.Page.ShouldBe(2);
        dto.Students.TotalCount.ShouldBe(5);
        dto.Students.Items[0].Cells.Single().State.ShouldBe(GradebookCellState.Missing); // nothing for the first student
        dto.Students.Items[1].Cells.Single().Mark.ShouldBe(90m);
        dto.Students.Items[1].Result.ShouldBe(GradebookResult.Pass);
    }

    [Theory]
    [InlineData(0, 0, 1, 1)]
    [InlineData(-5, 1000, 1, 100)]
    public async Task Page_and_page_size_are_clamped(int page, int pageSize, int expectedPage, int expectedSize)
    {
        CallerCanGrade(true);
        GatewayReturns();

        await _service.GetAsync(_offering, new PageQuery(page, pageSize), CancellationToken.None);

        await _gateway.Received(1).GetAsync(_offering, true, expectedPage, expectedSize, Arg.Any<CancellationToken>());
    }
}
