using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Grades;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Content;

/// <summary>
/// Grades behind <see cref="IGradeGateway"/>. A submission is found only through the offering that owns its assignment (IDOR).
/// The student list selects PUBLISHED grades only, in the query itself, so a draft cannot be returned by a mapping mistake.
/// </summary>
internal sealed class GradeGateway(AppDbContext db, IClock clock) : IGradeGateway
{
    public void Add(Grade grade) => db.Grades.Add(grade);

    public Task<GradeContext?> FindContextAsync(Guid offeringId, Guid submissionId, CancellationToken cancellationToken) =>
        (from s in db.Submissions.AsNoTracking()
         join a in db.Assignments.AsNoTracking() on s.AssignmentId equals a.Id
         where s.Id == submissionId && a.OfferingId == offeringId
         select new GradeContext(s.Id, a.Id, s.StudentId, a.MaxMark))
        .FirstOrDefaultAsync(cancellationToken);

    public Task<Grade?> FindForUpdateAsync(Guid submissionId, CancellationToken cancellationToken) =>
        db.Grades.FirstOrDefaultAsync(g => g.SubmissionId == submissionId, cancellationToken);

    public Task<int> CountUngradedLatestSubmissionsAsync(Guid assignmentId, CancellationToken cancellationToken) =>
        db.Submissions.AsNoTracking()
            .Where(s => s.AssignmentId == assignmentId
                        && s.AttemptNo == db.Submissions
                            .Where(other => other.AssignmentId == s.AssignmentId && other.StudentId == s.StudentId)
                            .Max(other => other.AttemptNo)
                        && !db.Grades.Any(g => g.SubmissionId == s.Id))
            .CountAsync(cancellationToken);

    public async Task<IReadOnlyList<Grade>> ListDraftsForUpdateAsync(Guid assignmentId, CancellationToken cancellationToken) =>
        await (from g in db.Grades
               join s in db.Submissions on g.SubmissionId equals s.Id
               where s.AssignmentId == assignmentId && g.Status == GradeStatus.Draft
               orderby g.Id
               select g).ToListAsync(cancellationToken);

    public async Task<PagedResult<StudentGradeDto>> ListPublishedForStudentAsync(Guid studentId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var linked = StudentLinks.LinkedOfferingIds(db, studentId, clock.UtcNow);
        var query =
            from g in db.Grades.AsNoTracking()
            join s in db.Submissions.AsNoTracking() on g.SubmissionId equals s.Id
            join a in db.Assignments.AsNoTracking() on s.AssignmentId equals a.Id
            where s.StudentId == studentId
                  && g.Status == GradeStatus.Published
                  && g.ReleasedAt != null
                  && linked.Contains(a.OfferingId)
            select new { g, s, a };

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(x => x.g.ReleasedAt).ThenByDescending(x => x.g.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new
            {
                SubmissionId = x.s.Id,
                x.a.OfferingId,
                AssignmentId = x.a.Id,
                x.a.Title,
                x.s.AttemptNo,
                x.g.Mark,
                x.a.MaxMark,
                x.g.Feedback,
                x.g.ReleasedAt,
            })
            .ToListAsync(cancellationToken);

        var items = rows.Select(r => new StudentGradeDto(
            r.SubmissionId, r.OfferingId, r.AssignmentId, r.Title, r.AttemptNo, r.Mark, r.MaxMark, r.Feedback, r.ReleasedAt!.Value)).ToList();
        return new PagedResult<StudentGradeDto>(items, page, pageSize, total);
    }
}
