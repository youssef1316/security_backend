using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Assignments;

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
}
