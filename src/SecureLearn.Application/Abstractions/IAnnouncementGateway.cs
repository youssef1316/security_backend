using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Announcements;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Port for announcements. <c>offeringId == null</c> means the global (system-wide) ones. A lookup by id only finds the
/// announcement when it belongs to exactly that scope (an offering announcement is never found as global, and vice versa).
/// </summary>
public interface IAnnouncementGateway
{
    void Add(Announcement announcement);

    Task<PagedResult<AnnouncementDto>> ListAsync(Guid? offeringId, int page, int pageSize, CancellationToken cancellationToken);

    Task<AnnouncementDto?> GetAsync(Guid announcementId, CancellationToken cancellationToken);

    Task<Announcement?> FindForUpdateAsync(Guid? offeringId, Guid announcementId, CancellationToken cancellationToken);
}
