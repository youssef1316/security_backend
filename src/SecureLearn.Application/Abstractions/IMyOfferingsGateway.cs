using SecureLearn.Application.Common;
using SecureLearn.Application.Features.MyOfferings;

namespace SecureLearn.Application.Abstractions;

/// <summary>The offerings a student or a staff member is linked to right now (same conditions as the course-scope check).</summary>
public interface IMyOfferingsGateway
{
    /// <summary>Active and completed enrolments of a user who holds a valid global Student role (completed ones are read-only).</summary>
    Task<PagedResult<StudentOfferingDto>> ListStudentOfferingsAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Offerings where the user holds a valid TA or Lecturer course row.</summary>
    Task<PagedResult<StaffOfferingDto>> ListStaffOfferingsAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken);
}
