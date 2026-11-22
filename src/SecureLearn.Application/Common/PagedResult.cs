namespace SecureLearn.Application.Common;

/// <summary>One page of a list. Every list endpoint returns this (page size is capped, see <see cref="MaxPageSize"/>).</summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    /// <summary>Hard cap on the page size (BACKEND_RULES.md section 4).</summary>
    public const int MaxPageSize = 100;

    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);

    public static int ClampPageSize(int requested) => Math.Clamp(requested, 1, MaxPageSize);

    public static int ClampPage(int requested) => Math.Max(requested, 1);
}
