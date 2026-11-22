using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Assignments;
using SecureLearn.Domain.Entities;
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
            .Select(a => new AssignmentDto(a.Id, a.OfferingId, a.Title, a.Instructions, a.DueAt, a.MaxMark, a.CreatedAt, a.UpdatedAt))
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

    public Task<Assignment?> FindForUpdateAsync(Guid offeringId, Guid assignmentId, CancellationToken cancellationToken) =>
        db.Assignments.FirstOrDefaultAsync(a => a.Id == assignmentId && a.OfferingId == offeringId, cancellationToken);
}
