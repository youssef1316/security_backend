using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;

namespace SecureLearn.Application.Features.MyOfferings;

/// <summary>The "my offerings" lists of a student and of course staff. Own data only: the user comes from the session, never from the request.</summary>
public sealed class MyOfferingsService(IMyOfferingsGateway gateway, ICurrentUser currentUser)
{
    public async Task<Result<PagedResult<StudentOfferingDto>>> ListStudentOfferingsAsync(PageQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (currentUser.UserId is not { } userId)
        {
            return Result<PagedResult<StudentOfferingDto>>.Fail(Errors.Unauthorized());
        }

        return Result<PagedResult<StudentOfferingDto>>.Ok(await gateway.ListStudentOfferingsAsync(
            userId, PagedResult<StudentOfferingDto>.ClampPage(query.Page), PagedResult<StudentOfferingDto>.ClampPageSize(query.PageSize), cancellationToken));
    }

    public async Task<Result<PagedResult<StaffOfferingDto>>> ListStaffOfferingsAsync(PageQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (currentUser.UserId is not { } userId)
        {
            return Result<PagedResult<StaffOfferingDto>>.Fail(Errors.Unauthorized());
        }

        return Result<PagedResult<StaffOfferingDto>>.Ok(await gateway.ListStaffOfferingsAsync(
            userId, PagedResult<StaffOfferingDto>.ClampPage(query.Page), PagedResult<StaffOfferingDto>.ClampPageSize(query.PageSize), cancellationToken));
    }
}
