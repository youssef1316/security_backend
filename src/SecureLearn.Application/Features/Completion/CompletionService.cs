using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Enums;

namespace SecureLearn.Application.Features.Completion;

/// <summary>
/// Completes enrolments automatically. An ACTIVE enrolment becomes COMPLETED when ALL of these hold for its offering:
/// the semester end date has passed (UTC date from <see cref="IClock"/>), the weights of the graded assignments add up to
/// exactly 100, every graded assignment is fully published (see <see cref="ICompletionGateway.AllGradedAssignmentsPublishedAsync"/>),
/// and the student's course total (<see cref="CourseResultCalculator"/>) is at least the offering's passing grade.
/// Students below the passing grade stay active (there is no "failed" status). Each completion writes an
/// <c>enrolment.auto_complete</c> audit row with NO acting user (the system did it), in the same save as the status change.
/// <para>Runs after a "publish all" and from the daily <c>CompletionBackgroundService</c> (an offering whose last publish happened
/// BEFORE its end date is only completed by the daily run). It acts on no request data, so it is not tied to a signed-in user.</para>
/// </summary>
public sealed class CompletionService(ICompletionGateway gateway, IAuditLogger audit, IUnitOfWork unitOfWork, IClock clock)
{
    /// <summary>Offerings worth checking today (ended, with at least one active enrolment).</summary>
    public Task<IReadOnlyList<Guid>> ListOfferingsToEvaluateAsync(CancellationToken cancellationToken) =>
        gateway.ListEndedOfferingIdsWithActiveEnrolmentsAsync(Today(), cancellationToken);

    /// <summary>Checks one offering and completes the students who earned it. Returns how many enrolments were completed.</summary>
    public async Task<int> EvaluateOfferingAsync(Guid offeringId, CancellationToken cancellationToken)
    {
        var offering = await gateway.FindOfferingAsync(offeringId, cancellationToken);
        if (offering is null || Today() <= offering.EndDate)
        {
            return 0; // unknown offering, or the semester is not over yet ("after the end date": the end day itself still counts as running)
        }

        var assignments = await gateway.ListGradedAssignmentsAsync(offeringId, cancellationToken);
        if (assignments.Sum(a => a.WeightPercent) != 100m)
        {
            return 0; // the weights must total exactly 100% before anyone can complete
        }

        if (!await gateway.AllGradedAssignmentsPublishedAsync(offeringId, cancellationToken))
        {
            return 0;
        }

        var enrolments = await gateway.ListActiveEnrolmentsForUpdateAsync(offeringId, cancellationToken);
        if (enrolments.Count == 0)
        {
            return 0;
        }

        var marks = (await gateway.ListLatestPublishedMarksAsync(offeringId, cancellationToken))
            .ToLookup(m => m.StudentId);

        var completed = 0;
        foreach (var enrolment in enrolments)
        {
            var published = marks[enrolment.StudentId].ToDictionary(m => m.AssignmentId, m => m.Mark);
            var total = CourseResultCalculator.Total(assignments.Select(a =>
                new GradedAssignmentScore(a.MaxMark, a.WeightPercent, published.TryGetValue(a.Id, out var mark) ? mark : null)));
            if (total < offering.PassingGrade)
            {
                continue;
            }

            enrolment.ChangeStatus(EnrolmentStatus.Completed);
            audit.Add(new AuditEntry(
                AuditActions.EnrolmentAutoComplete, null, "enrolment", enrolment.Id.ToString(),
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["offeringId"] = offeringId,
                    ["studentId"] = enrolment.StudentId,
                    ["status"] = "completed",
                    ["auto"] = true,
                },
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["status"] = "active" },
                BySystem: true));
            completed++;
        }

        if (completed > 0)
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return completed;
    }

    private DateOnly Today() => DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
}
