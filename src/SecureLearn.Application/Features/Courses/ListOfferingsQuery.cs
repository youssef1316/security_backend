namespace SecureLearn.Application.Features.Courses;

/// <summary>Query string of <c>GET /api/director/offerings</c>: <c>?page=&amp;pageSize=</c> (page size 1..100).</summary>
public sealed record ListOfferingsQuery(int Page = 1, int PageSize = 20);
