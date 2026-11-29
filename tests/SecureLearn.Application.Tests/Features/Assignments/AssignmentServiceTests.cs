using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Assignments;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Tests.Features.Assignments;

/// <summary>The Course Director's assignment list (D98) at service level with fake ports (HTTP and database behaviour: integration tests).</summary>
public sealed class AssignmentServiceTests
{
    private readonly IAssignmentGateway _gateway = Substitute.For<IAssignmentGateway>();
    private readonly IAuditLogger _audit = Substitute.For<IAuditLogger>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly Guid _offering = Guid.NewGuid();
    private readonly AssignmentService _service;

    public AssignmentServiceTests() => _service = new AssignmentService(_gateway, _audit, _unitOfWork, _currentUser);

    [Fact]
    public async Task The_director_list_returns_the_gateway_page_without_writing_or_auditing_anything()
    {
        var page = new PagedResult<DirectorAssignmentDto>(
            [new DirectorAssignmentDto(Guid.NewGuid(), _offering, "Essay 1", DateTimeOffset.UnixEpoch, 100m)], 2, 5, 6);
        _gateway.ListForDirectorAsync(_offering, 2, 5, Arg.Any<CancellationToken>()).Returns(page);

        var result = await _service.ListForDirectorAsync(_offering, new PageQuery(2, 5), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(page);
        _audit.DidNotReceiveWithAnyArgs().Add(default!);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Fact]
    public async Task The_director_list_clamps_a_page_and_page_size_that_got_past_the_validator()
    {
        _gateway.ListForDirectorAsync(default, default, default, default)
            .ReturnsForAnyArgs(new PagedResult<DirectorAssignmentDto>([], 1, 100, 0));

        await _service.ListForDirectorAsync(_offering, new PageQuery(-3, 5000), CancellationToken.None);

        await _gateway.Received(1).ListForDirectorAsync(_offering, 1, 100, Arg.Any<CancellationToken>());
    }

    // ---------- graded weight ----------

    private static readonly DateTimeOffset Due = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private CreateAssignmentRequest Graded(decimal weight, int? week = null) =>
        new("Essay", null, Due, 100m, week, IsGraded: true, WeightPercent: weight);

    [Fact]
    public async Task A_graded_assignment_that_keeps_the_total_at_or_below_100_is_created()
    {
        _currentUser.UserId.Returns(Guid.NewGuid());
        _gateway.SumGradedWeightAsync(_offering, null, Arg.Any<CancellationToken>()).Returns(70m);

        var result = await _service.CreateAsync(_offering, Graded(30m, week: 4), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue(); // 70 + 30 = 100 exactly
        result.Value!.IsGraded.ShouldBeTrue();
        result.Value.WeightPercent.ShouldBe(30m);
        result.Value.WeekNumber.ShouldBe(4);
        _gateway.Received(1).Add(Arg.Any<Assignment>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_graded_assignment_that_would_push_the_total_above_100_is_refused_with_422_and_nothing_is_stored()
    {
        _currentUser.UserId.Returns(Guid.NewGuid());
        _gateway.SumGradedWeightAsync(_offering, null, Arg.Any<CancellationToken>()).Returns(70m);

        var result = await _service.CreateAsync(_offering, Graded(30.01m), CancellationToken.None);

        result.Error!.Code.ShouldBe("assignment.weight_exceeds_total");
        result.Error.Kind.ShouldBe(ErrorKind.Unprocessable);
        _gateway.DidNotReceiveWithAnyArgs().Add(default!);
        _audit.DidNotReceiveWithAnyArgs().Add(default!);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
    }

    [Fact]
    public async Task An_ungraded_assignment_never_looks_at_the_weights()
    {
        _currentUser.UserId.Returns(Guid.NewGuid());

        var result = await _service.CreateAsync(_offering, new CreateAssignmentRequest("Quiz", null, Due, 10m), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value!.IsGraded.ShouldBeFalse();
        result.Value.WeightPercent.ShouldBeNull();
        await _gateway.DidNotReceiveWithAnyArgs().SumGradedWeightAsync(default, default, default);
    }

    private Assignment Existing(bool graded = false, decimal? weight = null)
    {
        var assignment = Assignment.Create(_offering, "Essay", null, Due, 100m, Guid.NewGuid(), null, graded, weight);
        _gateway.FindForUpdateAsync(_offering, assignment.Id, Arg.Any<CancellationToken>()).Returns(assignment);
        return assignment;
    }

    private static UpdateAssignmentRequest UpdateTo(bool graded, decimal? weight) =>
        new("Essay", null, Due, 100m, null, graded, weight);

    [Fact]
    public async Task Update_leaves_out_the_assignment_itself_when_it_adds_up_the_other_weights()
    {
        _currentUser.UserId.Returns(Guid.NewGuid());
        var assignment = Existing(graded: true, weight: 40m);
        _gateway.SumGradedWeightAsync(_offering, assignment.Id, Arg.Any<CancellationToken>()).Returns(60m);

        var result = await _service.UpdateAsync(_offering, assignment.Id, UpdateTo(true, 40m), CancellationToken.None);
        var raised = await _service.UpdateAsync(_offering, assignment.Id, UpdateTo(true, 45m), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        raised.Error!.Code.ShouldBe("assignment.weight_exceeds_total"); // 60 + 45 = 105
        assignment.WeightPercent.ShouldBe(40m);                         // the refused change was not applied
    }

    [Fact]
    public async Task Once_a_grade_is_published_graded_and_weight_are_locked_with_409_but_other_fields_still_change()
    {
        _currentUser.UserId.Returns(Guid.NewGuid());
        var assignment = Existing(graded: true, weight: 40m);
        _gateway.HasPublishedGradeAsync(assignment.Id, Arg.Any<CancellationToken>()).Returns(true);
        _gateway.SumGradedWeightAsync(default, default, default).ReturnsForAnyArgs(0m);

        var weight = await _service.UpdateAsync(_offering, assignment.Id, UpdateTo(true, 10m), CancellationToken.None);
        var ungrade = await _service.UpdateAsync(_offering, assignment.Id, UpdateTo(false, null), CancellationToken.None);
        var title = await _service.UpdateAsync(_offering, assignment.Id, UpdateTo(true, 40m) with { Title = "Renamed" }, CancellationToken.None);

        weight.Error!.Code.ShouldBe("assignment.grading_locked");
        weight.Error.Kind.ShouldBe(ErrorKind.Conflict);
        ungrade.Error!.Kind.ShouldBe(ErrorKind.Conflict);
        assignment.IsGraded.ShouldBeTrue();
        assignment.WeightPercent.ShouldBe(40m);
        title.IsSuccess.ShouldBeTrue();
        assignment.Title.ShouldBe("Renamed");
    }

    [Fact]
    public async Task An_ungraded_assignment_can_become_graded_while_nothing_is_published()
    {
        _currentUser.UserId.Returns(Guid.NewGuid());
        var assignment = Existing();
        _gateway.SumGradedWeightAsync(_offering, assignment.Id, Arg.Any<CancellationToken>()).Returns(20m);

        var result = await _service.UpdateAsync(_offering, assignment.Id, UpdateTo(true, 80m), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        assignment.IsGraded.ShouldBeTrue();
        assignment.WeightPercent.ShouldBe(80m);
    }
}
