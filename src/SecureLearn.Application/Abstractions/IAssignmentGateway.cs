using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Assignments;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Abstractions;

/// <summary>Port for assignments, scoped by offering (an assignment id of another offering is not found). Writes do not save.</summary>
public interface IAssignmentGateway
{
    void Add(Assignment assignment);

    Task<PagedResult<AssignmentDto>> ListAsync(Guid offeringId, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Same rows and order as <see cref="ListAsync"/>, but only the five fields a Course Director may see (no instructions, D98).</summary>
    Task<PagedResult<DirectorAssignmentDto>> ListForDirectorAsync(Guid offeringId, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>
    /// The sum of <c>weight_percent</c> of the offering's GRADED, not deleted assignments, leaving out
    /// <paramref name="exceptAssignmentId"/> (the one being edited). 0 when there are none.
    /// </summary>
    Task<decimal> SumGradedWeightAsync(Guid offeringId, Guid? exceptAssignmentId, CancellationToken cancellationToken);

    /// <summary>True when at least one grade of a submission of the assignment is already published.</summary>
    Task<bool> HasPublishedGradeAsync(Guid assignmentId, CancellationToken cancellationToken);

    /// <summary>The tracked entity, or null when it is not in this offering (or is deleted).</summary>
    Task<Assignment?> FindForUpdateAsync(Guid offeringId, Guid assignmentId, CancellationToken cancellationToken);
}
