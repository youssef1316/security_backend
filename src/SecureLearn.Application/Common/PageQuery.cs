namespace SecureLearn.Application.Common;

/// <summary>Query string of a plain list endpoint: <c>?page=&amp;pageSize=</c> (page size 1..100).</summary>
public sealed record PageQuery(int Page = 1, int PageSize = 20);
