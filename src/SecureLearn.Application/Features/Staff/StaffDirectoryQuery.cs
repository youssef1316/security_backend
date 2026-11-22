namespace SecureLearn.Application.Features.Staff;

/// <summary>Query string of <c>GET /api/staff-directory</c>: <c>?role=TA|Lecturer&amp;q=&amp;page=&amp;pageSize=</c>.</summary>
public sealed record StaffDirectoryQuery(string? Role = null, string? Q = null, int Page = 1, int PageSize = 20);
