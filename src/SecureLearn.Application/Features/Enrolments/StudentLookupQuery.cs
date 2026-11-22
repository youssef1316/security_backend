namespace SecureLearn.Application.Features.Enrolments;

/// <summary>Query string of <c>GET /api/students-admin/students</c>: <c>?q=&amp;page=&amp;pageSize=</c> (page size 1..100).</summary>
public sealed record StudentLookupQuery(string? Q = null, int Page = 1, int PageSize = 20);
