using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Materials;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Port for course materials. Every read is scoped by the offering (a material id of another offering is simply not found,
/// the IDOR rule) and ignores soft-deleted rows. <c>visibleAt</c> is the student rule: only materials that are not hidden
/// (<c>is_hidden</c> false) and have <c>visible_from</c> null or not after that moment; pass null for staff (they see everything). Writes only change
/// tracked state: the service saves once with the audit row.
/// </summary>
public interface IMaterialGateway
{
    void Add(CourseMaterial material);

    Task<PagedResult<MaterialDto>> ListAsync(Guid offeringId, DateTimeOffset? visibleAt, int page, int pageSize, CancellationToken cancellationToken);

    Task<MaterialFile?> FindFileAsync(Guid offeringId, Guid materialId, DateTimeOffset? visibleAt, CancellationToken cancellationToken);

    /// <summary>The tracked entity (for the soft delete), or null.</summary>
    Task<CourseMaterial?> FindForUpdateAsync(Guid offeringId, Guid materialId, CancellationToken cancellationToken);
}
