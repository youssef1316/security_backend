using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Assignments;

/// <summary>
/// Assignments of one offering: list (anyone who may view the content), create and update (TA / Lecturer). The caller's
/// right to the offering is decided BEFORE these methods run, by <c>[RequireCourseAction]</c> on the route; an assignment
/// id that belongs to another offering is "not found" (IDOR).
/// </summary>
public sealed class AssignmentService(IAssignmentGateway gateway, IAuditLogger audit, IUnitOfWork unitOfWork, ICurrentUser currentUser)
{
    public async Task<Result<PagedResult<AssignmentDto>>> ListAsync(Guid offeringId, PageQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Result<PagedResult<AssignmentDto>>.Ok(await gateway.ListAsync(
            offeringId, PagedResult<AssignmentDto>.ClampPage(query.Page), PagedResult<AssignmentDto>.ClampPageSize(query.PageSize), cancellationToken));
    }

    /// <summary>The Course Director's minimal list (D98). The scope check (<c>ViewSubmissions</c>) already ran on the route.</summary>
    public async Task<Result<PagedResult<DirectorAssignmentDto>>> ListForDirectorAsync(Guid offeringId, PageQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Result<PagedResult<DirectorAssignmentDto>>.Ok(await gateway.ListForDirectorAsync(
            offeringId, PagedResult<DirectorAssignmentDto>.ClampPage(query.Page), PagedResult<DirectorAssignmentDto>.ClampPageSize(query.PageSize), cancellationToken));
    }

    public async Task<Result<AssignmentDto>> CreateAsync(Guid offeringId, CreateAssignmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<AssignmentDto>.Fail(Errors.Unauthorized());
        }

        // Npgsql only accepts offset 0 for timestamptz.
        var assignment = Assignment.Create(
            offeringId, request.Title!, request.Instructions, request.DueAt!.Value.ToUniversalTime(), request.MaxMark!.Value, actorId);
        gateway.Add(assignment);

        audit.Add(new AuditEntry(AuditActions.AssignmentCreate, actorId, "assignment", assignment.Id.ToString(), Values(assignment)));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<AssignmentDto>.Ok(ToDto(assignment));
    }

    public async Task<Result<AssignmentDto>> UpdateAsync(Guid offeringId, Guid assignmentId, UpdateAssignmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<AssignmentDto>.Fail(Errors.Unauthorized());
        }

        var assignment = await gateway.FindForUpdateAsync(offeringId, assignmentId, cancellationToken);
        if (assignment is null)
        {
            return Result<AssignmentDto>.Fail(Errors.NotFound("assignment.not_found", "The assignment was not found."));
        }

        var before = Values(assignment);
        assignment.Update(request.Title!, request.Instructions, request.DueAt!.Value.ToUniversalTime(), request.MaxMark!.Value);
        audit.Add(new AuditEntry(AuditActions.AssignmentUpdate, actorId, "assignment", assignment.Id.ToString(), Values(assignment), before));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<AssignmentDto>.Ok(ToDto(assignment));
    }

    private static Dictionary<string, object?> Values(Assignment a) => new(StringComparer.Ordinal)
    {
        ["offeringId"] = a.OfferingId,
        ["title"] = a.Title,
        ["dueAt"] = a.DueAt,
        ["maxMark"] = a.MaxMark,
        ["hasInstructions"] = a.Instructions is not null,
    };

    private static AssignmentDto ToDto(Assignment a) =>
        new(a.Id, a.OfferingId, a.Title, a.Instructions, a.DueAt, a.MaxMark, a.CreatedAt, a.UpdatedAt);
}
