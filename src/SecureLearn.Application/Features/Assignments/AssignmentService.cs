using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Assignments;

/// <summary>
/// Assignments of one offering: list (anyone who may view the content), create and update (TA / Lecturer). The caller's
/// right to the offering is decided BEFORE these methods run, by <c>[RequireCourseAction]</c> on the route; an assignment
/// id that belongs to another offering is "not found" (IDOR). A graded assignment carries a weight (percent of the course
/// total); the weights of one offering may not exceed 100 in total (422 <c>assignment.weight_exceeds_total</c>).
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

        if (await WeightError(offeringId, null, request.IsGraded ?? false, request.WeightPercent, cancellationToken) is { } tooHeavy)
        {
            return Result<AssignmentDto>.Fail(tooHeavy);
        }

        // Npgsql only accepts offset 0 for timestamptz.
        var assignment = Assignment.Create(
            offeringId, request.Title!, request.Instructions, request.DueAt!.Value.ToUniversalTime(), request.MaxMark!.Value, actorId,
            request.WeekNumber, request.IsGraded ?? false, request.WeightPercent);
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

        // Once a grade is published the assignment's place in the course total is frozen: students have seen marks built on it.
        var isGraded = request.IsGraded ?? false;
        var gradingChanged = assignment.IsGraded != isGraded || assignment.WeightPercent != request.WeightPercent;
        if (gradingChanged && await gateway.HasPublishedGradeAsync(assignmentId, cancellationToken))
        {
            return Result<AssignmentDto>.Fail(Errors.Conflict(
                "assignment.grading_locked", "Grades of this assignment are already published, so 'graded' and its weight can no longer change."));
        }

        if (gradingChanged && await WeightError(offeringId, assignmentId, isGraded, request.WeightPercent, cancellationToken) is { } tooHeavy)
        {
            return Result<AssignmentDto>.Fail(tooHeavy);
        }

        var before = Values(assignment);
        assignment.Update(
            request.Title!, request.Instructions, request.DueAt!.Value.ToUniversalTime(), request.MaxMark!.Value,
            request.WeekNumber, isGraded, request.WeightPercent);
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
        ["weekNumber"] = a.WeekNumber,
        ["isGraded"] = a.IsGraded,
        ["weightPercent"] = a.WeightPercent,
    };

    // The graded weights of an offering may never add up to more than 100 (a total of exactly 100 is only needed before
    // students can complete, so it can be built up one assignment at a time). Two requests at the very same moment could
    // still overshoot; completion also needs exactly 100, so the overshoot would only block completion until fixed.
    private async Task<Error?> WeightError(Guid offeringId, Guid? exceptAssignmentId, bool isGraded, decimal? weightPercent, CancellationToken cancellationToken)
    {
        if (!isGraded || weightPercent is not { } weight)
        {
            return null;
        }

        var others = await gateway.SumGradedWeightAsync(offeringId, exceptAssignmentId, cancellationToken);
        return others + weight > 100m
            ? Errors.Unprocessable(
                "assignment.weight_exceeds_total",
                $"The graded assignments of this course would add up to {others + weight}%. The total may not exceed 100%.",
                new Dictionary<string, string[]>(StringComparer.Ordinal)
                {
                    ["weightPercent"] = [$"Only {100m - others}% of the course total is left."],
                })
            : null;
    }

    private static AssignmentDto ToDto(Assignment a) =>
        new(a.Id, a.OfferingId, a.Title, a.Instructions, a.DueAt, a.MaxMark, a.CreatedAt, a.UpdatedAt, a.WeekNumber, a.IsGraded, a.WeightPercent);
}
