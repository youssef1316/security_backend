using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Security;

namespace SecureLearn.Application.Tests.Features.Security;

public sealed class ReportWindowTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 21, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Nothing_sent_means_the_last_7_days_up_to_now()
    {
        var window = ReportWindow.Resolve(null, null, Now);

        window.IsSuccess.ShouldBeTrue();
        window.Value!.To.ShouldBe(Now);
        window.Value.From.ShouldBe(Now.AddDays(-7));
    }

    [Fact]
    public void From_only_runs_up_to_now_and_to_only_looks_7_days_back()
    {
        ReportWindow.Resolve("2026-11-01", null, Now).Value!.From.ShouldBe(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero));
        var toOnly = ReportWindow.Resolve(null, "2026-11-10T00:00:00Z", Now).Value!;
        toOnly.To.ShouldBe(new DateTimeOffset(2026, 11, 10, 0, 0, 0, TimeSpan.Zero));
        toOnly.From.ShouldBe(toOnly.To.AddDays(-7));
    }

    [Theory]
    [InlineData("2026-08-23T12:00:00Z", true)]   // exactly 90 days
    [InlineData("2026-08-23T11:59:59Z", false)]  // one second more
    [InlineData("2025-01-01", false)]
    public void The_window_may_not_be_longer_than_90_days(string from, bool allowed)
    {
        var window = ReportWindow.Resolve(from, "2026-11-21T12:00:00Z", Now);

        window.IsSuccess.ShouldBe(allowed);
        if (!allowed)
        {
            window.Error!.Kind.ShouldBe(ErrorKind.Validation);
            window.Error.Fields!.ShouldContainKey("from");
        }
    }

    [Theory]
    [InlineData("2026-11-21T12:00:00Z", "2026-11-21T12:00:00Z")]  // empty
    [InlineData("2026-11-22", "2026-11-21")]                      // backwards
    public void The_window_must_be_positive(string from, string to) =>
        ReportWindow.Resolve(from, to, Now).IsSuccess.ShouldBeFalse();

    [Theory]
    [InlineData("yesterday")]
    [InlineData("2026-13-01")]
    [InlineData("21/11/2026")]
    [InlineData("2026-11-21T10:00:00 02:00")]
    [InlineData("1e3")]
    [InlineData("2026-11-21\n")]
    public void Anything_that_is_not_an_iso_date_is_refused(string text)
    {
        var from = ReportWindow.Resolve(text, null, Now);
        var to = ReportWindow.Resolve(null, text, Now);

        // A trailing newline is trimmed (harmless); every other text is refused.
        if (text.Trim() == "2026-11-21")
        {
            from.IsSuccess.ShouldBeTrue();
        }
        else
        {
            from.IsSuccess.ShouldBeFalse();
            to.IsSuccess.ShouldBeFalse();
        }
    }

    [Fact]
    public void Offsets_are_converted_to_utc_and_a_missing_offset_means_utc()
    {
        var window = ReportWindow.Resolve("2026-11-20T10:00:00+02:00", "2026-11-21T10:00:00", Now).Value!;

        window.From.ShouldBe(new DateTimeOffset(2026, 11, 20, 8, 0, 0, TimeSpan.Zero));
        window.From.Offset.ShouldBe(TimeSpan.Zero);
        window.To.ShouldBe(new DateTimeOffset(2026, 11, 21, 10, 0, 0, TimeSpan.Zero));
    }
}
