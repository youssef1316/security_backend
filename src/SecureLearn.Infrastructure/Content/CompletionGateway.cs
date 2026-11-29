using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Features.Completion;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Content;

/// <summary>
/// The data behind the automatic completion check. A student's "latest submission" of an assignment is the one with the
/// highest attempt number (the same rule as the attempt counter). Joins on courses and assignments apply the soft-delete filters,
/// so an offering of a deleted course or a deleted assignment is never part of the result. Reads are projections.
/// </summary>
internal sealed class CompletionGateway(AppDbContext db) : ICompletionGateway
{
    public Task<CompletionOffering?> FindOfferingAsync(Guid offeringId, CancellationToken cancellationToken) =>
        (from offering in db.CourseOfferings.AsNoTracking()
         join course in db.Courses.AsNoTracking() on offering.CourseId equals course.Id
         where offering.Id == offeringId
         select new CompletionOffering(offering.Id, offering.EndDate, offering.PassingGrade))
        .Cast<CompletionOffering?>().FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListEndedOfferingIdsWithActiveEnrolmentsAsync(DateOnly today, CancellationToken cancellationToken) =>
        await (from offering in db.CourseOfferings.AsNoTracking()
               join course in db.Courses.AsNoTracking() on offering.CourseId equals course.Id
               where offering.EndDate < today
                     && db.Enrolments.Any(e => e.OfferingId == offering.Id && e.Status == EnrolmentStatus.Active)
               orderby offering.EndDate, offering.Id
               select offering.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<CompletionAssignment>> ListGradedAssignmentsAsync(Guid offeringId, CancellationToken cancellationToken) =>
        await db.Assignments.AsNoTracking()
            .Where(a => a.OfferingId == offeringId && a.IsGraded)
            .OrderBy(a => a.Id)
            .Select(a => new CompletionAssignment(a.Id, a.MaxMark, a.WeightPercent ?? 0m))
            .ToListAsync(cancellationToken);

    public async Task<bool> AllGradedAssignmentsPublishedAsync(Guid offeringId, CancellationToken cancellationToken)
    {
        var anyUnpublished = await LatestSubmissions(offeringId)
            .Where(s => !db.Grades.Any(g => g.SubmissionId == s.Id && g.Status == GradeStatus.Published))
            .AnyAsync(cancellationToken);
        return !anyUnpublished;
    }

    public async Task<IReadOnlyList<LatestPublishedMark>> ListLatestPublishedMarksAsync(Guid offeringId, CancellationToken cancellationToken) =>
        await (from s in LatestSubmissions(offeringId)
               join g in db.Grades.AsNoTracking() on s.Id equals g.SubmissionId
               where g.Status == GradeStatus.Published
               select new LatestPublishedMark(s.StudentId, s.AssignmentId, g.Mark))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Enrolment>> ListActiveEnrolmentsForUpdateAsync(Guid offeringId, CancellationToken cancellationToken) =>
        await db.Enrolments
            .Where(e => e.OfferingId == offeringId && e.Status == EnrolmentStatus.Active)
            .OrderBy(e => e.Id)
            .ToListAsync(cancellationToken);

    // Every student's highest-attempt submission of every graded assignment of the offering.
    private IQueryable<Submission> LatestSubmissions(Guid offeringId) =>
        from s in db.Submissions.AsNoTracking()
        join a in db.Assignments.AsNoTracking() on s.AssignmentId equals a.Id
        where a.OfferingId == offeringId
              && a.IsGraded
              && s.AttemptNo == db.Submissions
                  .Where(other => other.AssignmentId == s.AssignmentId && other.StudentId == s.StudentId)
                  .Max(other => other.AttemptNo)
        select s;
}
