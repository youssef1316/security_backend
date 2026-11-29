using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Assignments;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Content;

/// <summary>Assignments behind <see cref="IAssignmentGateway"/>, scoped by offering; deleted rows are hidden by the global filter.</summary>
internal sealed class AssignmentGateway(AppDbContext db) : IAssignmentGateway
{
    public void Add(Assignment assignment) => db.Assignments.Add(assignment);

    public async Task<PagedResult<AssignmentDto>> ListAsync(Guid offeringId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.Assignments.AsNoTracking().Where(a => a.OfferingId == offeringId);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(a => a.DueAt).ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(a => new AssignmentDto(a.Id, a.OfferingId, a.Title, a.Instructions, a.DueAt, a.MaxMark, a.CreatedAt, a.UpdatedAt, a.WeekNumber, a.IsGraded, a.WeightPercent))
            .ToListAsync(cancellationToken);
        return new PagedResult<AssignmentDto>(items, page, pageSize, total);
    }

    public async Task<PagedResult<DirectorAssignmentDto>> ListForDirectorAsync(Guid offeringId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = db.Assignments.AsNoTracking().Where(a => a.OfferingId == offeringId);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(a => a.DueAt).ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(a => new DirectorAssignmentDto(a.Id, a.OfferingId, a.Title, a.DueAt, a.MaxMark)) // no Instructions column is read
            .ToListAsync(cancellationToken);
        return new PagedResult<DirectorAssignmentDto>(items, page, pageSize, total);
    }

    public async Task<decimal> SumGradedWeightAsync(Guid offeringId, Guid? exceptAssignmentId, CancellationToken cancellationToken) =>
        await db.Assignments.AsNoTracking()
            .Where(a => a.OfferingId == offeringId && a.IsGraded && (exceptAssignmentId == null || a.Id != exceptAssignmentId))
            .SumAsync(a => a.WeightPercent ?? 0m, cancellationToken);

    public Task<bool> HasPublishedGradeAsync(Guid assignmentId, CancellationToken cancellationToken) =>
        (from g in db.Grades.AsNoTracking()
         join s in db.Submissions.AsNoTracking() on g.SubmissionId equals s.Id
         where s.AssignmentId == assignmentId && g.Status == GradeStatus.Published
         select g.Id).AnyAsync(cancellationToken);

    public Task<Assignment?> FindForUpdateAsync(Guid offeringId, Guid assignmentId, CancellationToken cancellationToken) =>
        db.Assignments.FirstOrDefaultAsync(a => a.Id == assignmentId && a.OfferingId == offeringId, cancellationToken);
}
