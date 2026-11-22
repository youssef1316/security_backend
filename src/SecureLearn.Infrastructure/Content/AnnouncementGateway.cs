using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Announcements;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Content;

/// <summary>
/// Announcements behind <see cref="IAnnouncementGateway"/>. A null offering id means global; the two scopes never mix
/// (an offering announcement is not found as global and the other way round). The author's name is looked up with a sub-query
/// that also sees soft-deleted users, so an announcement stays listed after its author is removed.
/// </summary>
internal sealed class AnnouncementGateway(AppDbContext db) : IAnnouncementGateway
{
    public void Add(Announcement announcement) => db.Announcements.Add(announcement);

    public async Task<PagedResult<AnnouncementDto>> ListAsync(Guid? offeringId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query = InScope(offeringId);
        var total = await query.CountAsync(cancellationToken);
        var items = await Project(query)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken);
        return new PagedResult<AnnouncementDto>(items, page, pageSize, total);
    }

    public Task<AnnouncementDto?> GetAsync(Guid announcementId, CancellationToken cancellationToken) =>
        Project(db.Announcements.AsNoTracking().Where(a => a.Id == announcementId))
            .Cast<AnnouncementDto?>().FirstOrDefaultAsync(cancellationToken);

    public Task<Announcement?> FindForUpdateAsync(Guid? offeringId, Guid announcementId, CancellationToken cancellationToken) =>
        offeringId is { } offering
            ? db.Announcements.FirstOrDefaultAsync(a => a.Id == announcementId && a.OfferingId == offering, cancellationToken)
            : db.Announcements.FirstOrDefaultAsync(a => a.Id == announcementId && a.OfferingId == null, cancellationToken);

    private IQueryable<Announcement> InScope(Guid? offeringId) =>
        offeringId is { } offering
            ? db.Announcements.AsNoTracking().Where(a => a.OfferingId == offering)
            : db.Announcements.AsNoTracking().Where(a => a.OfferingId == null);

    private IQueryable<AnnouncementDto> Project(IQueryable<Announcement> query) =>
        query
            .OrderByDescending(a => a.PublishedAt).ThenByDescending(a => a.Id)
            .Select(a => new AnnouncementDto(
                a.Id, a.OfferingId, a.Title, a.Body,
                db.Users.IgnoreQueryFilters().Where(u => u.Id == a.AuthorId).Select(u => u.FullName).FirstOrDefault(),
                a.PublishedAt));
}
