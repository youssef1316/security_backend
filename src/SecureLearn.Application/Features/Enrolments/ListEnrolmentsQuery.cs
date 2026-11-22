namespace SecureLearn.Application.Features.Enrolments;

/// <summary>Query string of <c>GET /api/students-admin/offerings/{offeringId}/enrolments</c>: <c>?status=&amp;page=&amp;pageSize=</c> (page size 1..100).</summary>
public sealed record ListEnrolmentsQuery(string? Status = null, int Page = 1, int PageSize = 20);
