namespace SecureLearn.Application.Features.Enrolments;

/// <summary>Query string of <c>GET /api/students-admin/offerings</c>: <c>?page=&amp;pageSize=</c> (page size 1..100).</summary>
public sealed record ListEnrolmentOfferingsQuery(int Page = 1, int PageSize = 20);
