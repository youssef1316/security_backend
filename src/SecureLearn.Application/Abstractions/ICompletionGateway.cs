using SecureLearn.Application.Features.Completion;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Port for the automatic completion check. "Latest submission" = a student's submission with the highest attempt number.
/// Reads are projections; <see cref="ListActiveEnrolmentsForUpdateAsync"/> returns tracked rows. Nothing saves here.
/// </summary>
public interface ICompletionGateway
{
    /// <summary>The offering, or null when it does not exist or its course is deleted.</summary>
    Task<CompletionOffering?> FindOfferingAsync(Guid offeringId, CancellationToken cancellationToken);

    /// <summary>Offerings that ended before <paramref name="today"/> and still have an active enrolment (the daily job's candidates).</summary>
    Task<IReadOnlyList<Guid>> ListEndedOfferingIdsWithActiveEnrolmentsAsync(DateOnly today, CancellationToken cancellationToken);

    /// <summary>The graded (not deleted) assignments of the offering.</summary>
    Task<IReadOnlyList<CompletionAssignment>> ListGradedAssignmentsAsync(Guid offeringId, CancellationToken cancellationToken);

    /// <summary>
    /// True when every student's latest submission of every graded assignment of the offering has a PUBLISHED grade
    /// (an assignment nobody submitted to counts as published: there is nothing to publish).
    /// </summary>
    Task<bool> AllGradedAssignmentsPublishedAsync(Guid offeringId, CancellationToken cancellationToken);

    /// <summary>The published mark of each student's latest submission, for the graded assignments of the offering.</summary>
    Task<IReadOnlyList<LatestPublishedMark>> ListLatestPublishedMarksAsync(Guid offeringId, CancellationToken cancellationToken);

    /// <summary>The tracked ACTIVE enrolments of the offering.</summary>
    Task<IReadOnlyList<Enrolment>> ListActiveEnrolmentsForUpdateAsync(Guid offeringId, CancellationToken cancellationToken);
}
