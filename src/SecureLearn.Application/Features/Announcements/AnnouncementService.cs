using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Announcements;

/// <summary>
/// Announcements. Per offering: list (anyone who may view the content), create / delete (TA, Lecturer: the route's
/// <c>[RequireCourseAction]</c> decides before these run). Global (offering = null): everyone signed in reads them, and ONLY
/// a System Admin posts or deletes them (the guide does not say who may, D73; the role policy on the route is the gate).
/// An announcement id from another scope is "not found" (IDOR). Delete is a soft delete.
/// </summary>
public sealed class AnnouncementService(
    IAnnouncementGateway gateway,
    IAuditLogger audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock)
{
    public Task<Result<PagedResult<AnnouncementDto>>> ListForOfferingAsync(Guid offeringId, PageQuery query, CancellationToken cancellationToken) =>
        ListAsync(offeringId, query, cancellationToken);

    public Task<Result<PagedResult<AnnouncementDto>>> ListGlobalAsync(PageQuery query, CancellationToken cancellationToken) =>
        ListAsync(null, query, cancellationToken);

    public Task<Result<AnnouncementDto>> CreateForOfferingAsync(Guid offeringId, CreateAnnouncementRequest request, CancellationToken cancellationToken) =>
        CreateAsync(offeringId, request, cancellationToken);

    public Task<Result<AnnouncementDto>> CreateGlobalAsync(CreateAnnouncementRequest request, CancellationToken cancellationToken) =>
        CreateAsync(null, request, cancellationToken);

    public Task<Result> DeleteForOfferingAsync(Guid offeringId, Guid announcementId, CancellationToken cancellationToken) =>
        DeleteAsync(offeringId, announcementId, cancellationToken);

    public Task<Result> DeleteGlobalAsync(Guid announcementId, CancellationToken cancellationToken) =>
        DeleteAsync(null, announcementId, cancellationToken);

    private async Task<Result<PagedResult<AnnouncementDto>>> ListAsync(Guid? offeringId, PageQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Result<PagedResult<AnnouncementDto>>.Ok(await gateway.ListAsync(
            offeringId, PagedResult<AnnouncementDto>.ClampPage(query.Page), PagedResult<AnnouncementDto>.ClampPageSize(query.PageSize), cancellationToken));
    }

    private async Task<Result<AnnouncementDto>> CreateAsync(Guid? offeringId, CreateAnnouncementRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<AnnouncementDto>.Fail(Errors.Unauthorized());
        }

        var announcement = Announcement.Publish(offeringId, actorId, request.Title!, request.Body!, clock.UtcNow);
        gateway.Add(announcement);
        audit.Add(new AuditEntry(
            AuditActions.AnnouncementCreate, actorId, "announcement", announcement.Id.ToString(),
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["offeringId"] = offeringId,
                ["scope"] = offeringId is null ? "global" : "offering",
                ["title"] = announcement.Title,
            }));
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var dto = await gateway.GetAsync(announcement.Id, cancellationToken);
        return dto is null
            ? Result<AnnouncementDto>.Fail(NotFound())
            : Result<AnnouncementDto>.Ok(dto);
    }

    private async Task<Result> DeleteAsync(Guid? offeringId, Guid announcementId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } actorId)
        {
            return Result.Fail(Errors.Unauthorized());
        }

        var announcement = await gateway.FindForUpdateAsync(offeringId, announcementId, cancellationToken);
        if (announcement is null)
        {
            return Result.Fail(NotFound());
        }

        announcement.MarkDeleted(clock.UtcNow);
        audit.Add(new AuditEntry(
            AuditActions.AnnouncementDelete, actorId, "announcement", announcement.Id.ToString(), null,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["offeringId"] = offeringId,
                ["scope"] = offeringId is null ? "global" : "offering",
                ["title"] = announcement.Title,
            }));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok();
    }

    private static Error NotFound() => Errors.NotFound("announcement.not_found", "The announcement was not found.");
}
