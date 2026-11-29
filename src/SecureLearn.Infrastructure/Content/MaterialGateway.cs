using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Materials;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Content;

/// <summary>
/// Course materials behind <see cref="IMaterialGateway"/>. Every query is scoped by the offering id (so a material of another
/// offering is not found); the global soft-delete filter hides deleted rows. Reads are <c>AsNoTracking</c> projections and never select
/// the storage key into a client DTO.
/// </summary>
internal sealed class MaterialGateway(AppDbContext db) : IMaterialGateway
{
    public void Add(CourseMaterial material) => db.CourseMaterials.Add(material);

    public async Task<PagedResult<MaterialDto>> ListAsync(
        Guid offeringId, DateTimeOffset? visibleAt, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = Visible(offeringId, visibleAt);
        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id) // ids are time-ordered (v7), so ties are still newest first
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(m => new MaterialDto(m.Id, m.OfferingId, m.Title, m.ContentType, m.SizeBytes, m.Sha256, m.VisibleFrom, m.CreatedAt, m.WeekNumber, m.IsHidden))
            .ToListAsync(cancellationToken);
        return new PagedResult<MaterialDto>(items, page, pageSize, total);
    }

    public Task<MaterialFile?> FindFileAsync(Guid offeringId, Guid materialId, DateTimeOffset? visibleAt, CancellationToken cancellationToken) =>
        Visible(offeringId, visibleAt)
            .Where(m => m.Id == materialId)
            .Select(m => new MaterialFile(m.StorageKey, m.Title, m.ContentType, m.SizeBytes))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<CourseMaterial?> FindForUpdateAsync(Guid offeringId, Guid materialId, CancellationToken cancellationToken) =>
        db.CourseMaterials.FirstOrDefaultAsync(m => m.Id == materialId && m.OfferingId == offeringId, cancellationToken);

    // visibleAt == null: staff, no visibility filter. Otherwise the student rule: not hidden, and visible_from is empty or already passed.
    private IQueryable<CourseMaterial> Visible(Guid offeringId, DateTimeOffset? visibleAt) =>
        visibleAt is { } at
            ? db.CourseMaterials.AsNoTracking().Where(m => m.OfferingId == offeringId && !m.IsHidden && (m.VisibleFrom == null || m.VisibleFrom <= at))
            : db.CourseMaterials.AsNoTracking().Where(m => m.OfferingId == offeringId);
}
