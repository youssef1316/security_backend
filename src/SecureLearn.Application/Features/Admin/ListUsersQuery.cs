namespace SecureLearn.Application.Features.Admin;

/// <summary>Query string of <c>GET /api/admin/users</c>: <c>?q=&amp;page=&amp;pageSize=</c> (page size 1..100).</summary>
public sealed record ListUsersQuery(string? Q = null, int Page = 1, int PageSize = 20);
