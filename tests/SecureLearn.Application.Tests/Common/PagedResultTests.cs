using SecureLearn.Application.Common;

namespace SecureLearn.Application.Tests.Common;

public sealed class PagedResultTests
{
    [Theory]
    [InlineData(0, 10, 0)]
    [InlineData(1, 10, 1)]
    [InlineData(10, 10, 1)]
    [InlineData(11, 10, 2)]
    [InlineData(101, 100, 2)]
    public void TotalPages_rounds_up(int total, int pageSize, int expected)
    {
        var page = new PagedResult<int>([], 1, pageSize, total);

        page.TotalPages.ShouldBe(expected);
    }

    [Theory]
    [InlineData(-5, 1)]
    [InlineData(0, 1)]
    [InlineData(20, 20)]
    [InlineData(100, 100)]
    [InlineData(101, 100)]
    [InlineData(int.MaxValue, 100)]
    public void ClampPageSize_stays_between_1_and_100(int requested, int expected) =>
        PagedResult<int>.ClampPageSize(requested).ShouldBe(expected);

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(0, 1)]
    [InlineData(7, 7)]
    public void ClampPage_is_at_least_1(int requested, int expected) =>
        PagedResult<int>.ClampPage(requested).ShouldBe(expected);
}
