using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Grades;
using SecureLearn.Application.Features.Submissions;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Content;

/// <summary>
/// Submissions behind <see cref="ISubmissionGateway"/>. Staff queries are scoped by offering and assignment, student queries by
/// the student (and their linked offerings). Reads are <c>AsNoTracking</c> projections and never select the storage key into a client DTO.
/// </summary>
internal sealed class SubmissionGateway(AppDbContext db, IClock clock) : ISubmissionGateway
{
    public void Add(Submission submission) => db.Submissions.Add(submission);

    public Task<SubmissionTarget?> FindTargetAsync(Guid offeringId, Guid assignmentId, CancellationToken cancellationToken) =>
        db.Assignments.AsNoTracking()
            .Where(a => a.Id == assignmentId && a.OfferingId == offeringId)
            .Select(a => new SubmissionTarget(a.Id, a.Title, a.DueAt))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task LockAttemptsAsync(Guid assignmentId, Guid studentId, CancellationToken cancellationToken) =>
        // Interpolated = parameterised, never string concatenation. The key is derived from both ids, so only the same student's
        // submits to the same assignment wait for each other.
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({assignmentId.ToString() + ':' + studentId.ToString()}, 0))", cancellationToken);

    public async Task<int> NextAttemptNoAsync(Guid assignmentId, Guid studentId, CancellationToken cancellationToken)
    {
        var highest = await db.Submissions.AsNoTracking()
            .Where(s => s.AssignmentId == assignmentId && s.StudentId == studentId)
            .MaxAsync(s => (int?)s.AttemptNo, cancellationToken);
        return (highest ?? 0) + 1;
    }

    public async Task<PagedResult<StudentSubmissionDto>> ListForStudentAsync(Guid studentId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var linked = StudentLinks.LinkedOfferingIds(db, studentId, clock.UtcNow);
        var query =
            from s in db.Submissions.AsNoTracking()
            join a in db.Assignments.AsNoTracking() on s.AssignmentId equals a.Id
            where s.StudentId == studentId && linked.Contains(a.OfferingId)
            select new { s, a };

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(x => x.s.SubmittedAt).ThenByDescending(x => x.s.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new StudentSubmissionDto(
                x.s.Id, x.a.OfferingId, x.a.Id, x.a.Title, x.s.AttemptNo, x.s.OriginalFilename, x.s.ContentType,
                x.s.SizeBytes, x.s.Sha256, x.s.SubmittedAt, x.s.IsLate))
            .ToListAsync(cancellationToken);
        return new PagedResult<StudentSubmissionDto>(items, page, pageSize, total);
    }

    public Task<SubmissionFile?> FindStudentFileAsync(Guid studentId, Guid submissionId, CancellationToken cancellationToken)
    {
        var linked = StudentLinks.LinkedOfferingIds(db, studentId, clock.UtcNow);
        return (from s in db.Submissions.AsNoTracking()
                join a in db.Assignments.AsNoTracking() on s.AssignmentId equals a.Id
                where s.Id == submissionId && s.StudentId == studentId && linked.Contains(a.OfferingId)
                select new SubmissionFile(s.StorageKey, s.OriginalFilename, s.ContentType, s.SizeBytes))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<PagedResult<StaffSubmissionDto>> ListForStaffAsync(
        Guid offeringId, Guid assignmentId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query =
            from s in db.Submissions.AsNoTracking()
            join a in db.Assignments.AsNoTracking() on s.AssignmentId equals a.Id
            // A student who was soft-deleted afterwards still has submissions: keep them visible to staff.
            join u in db.Users.IgnoreQueryFilters().AsNoTracking() on s.StudentId equals u.Id
            join g in db.Grades.AsNoTracking() on s.Id equals g.SubmissionId into grades
            from g in grades.DefaultIfEmpty()
            where a.Id == assignmentId && a.OfferingId == offeringId
            select new { s, u, g };

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderBy(x => x.u.FullName).ThenBy(x => x.s.StudentId).ThenBy(x => x.s.AttemptNo)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new
            {
                x.s.Id,
                x.s.AssignmentId,
                x.s.StudentId,
                x.u.FullName,
                x.u.UniversityId,
                x.s.AttemptNo,
                x.s.OriginalFilename,
                x.s.ContentType,
                x.s.SizeBytes,
                x.s.Sha256,
                x.s.SubmittedAt,
                x.s.IsLate,
                GradeId = (Guid?)x.g.Id,
                GradeMark = (decimal?)x.g.Mark,
                GradeFeedback = x.g.Feedback,
                GradeStatus = (GradeStatus?)x.g.Status,
                GradeGradedBy = (Guid?)x.g.GradedBy,
                GradeUpdatedAt = (DateTimeOffset?)x.g.UpdatedAt,
                GradeReleasedAt = (DateTimeOffset?)x.g.ReleasedAt,
                GradeVersion = (uint?)x.g.Version,
            })
            .ToListAsync(cancellationToken);

        var items = rows.Select(r => new StaffSubmissionDto(
            r.Id, r.AssignmentId, r.StudentId, r.FullName, r.UniversityId, r.AttemptNo, r.OriginalFilename, r.ContentType,
            r.SizeBytes, r.Sha256, r.SubmittedAt, r.IsLate,
            r.GradeId is { } gradeId
                ? new GradeDto(
                    gradeId, r.Id, r.GradeMark!.Value, r.GradeFeedback,
                    r.GradeStatus == GradeStatus.Published ? "published" : "draft",
                    r.GradeGradedBy!.Value, r.GradeUpdatedAt!.Value, r.GradeReleasedAt, Application.Features.Grades.GradeVersion.ToETag(r.GradeVersion!.Value))
                : null)).ToList();
        return new PagedResult<StaffSubmissionDto>(items, page, pageSize, total);
    }

    public Task<SubmissionFile?> FindStaffFileAsync(Guid offeringId, Guid submissionId, CancellationToken cancellationToken) =>
        (from s in db.Submissions.AsNoTracking()
         join a in db.Assignments.AsNoTracking() on s.AssignmentId equals a.Id
         where s.Id == submissionId && a.OfferingId == offeringId
         select new SubmissionFile(s.StorageKey, s.OriginalFilename, s.ContentType, s.SizeBytes))
        .FirstOrDefaultAsync(cancellationToken);
}
