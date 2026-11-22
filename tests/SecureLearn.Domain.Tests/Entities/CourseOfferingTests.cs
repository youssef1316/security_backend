using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Tests.Entities;

public sealed class CourseOfferingTests
{
    private static readonly DateOnly Start = new(2026, 2, 1);

    private static CourseOffering Create(string year = "2025/26", DateOnly? start = null, DateOnly? end = null) =>
        CourseOffering.Create(TestData.Id(), TestData.Id(), year, "Spring", start ?? Start, end ?? Start.AddMonths(4));

    [Fact]
    public void Create_accepts_a_valid_offering()
    {
        var offering = Create();

        offering.AcademicYear.ShouldBe("2025/26");
        offering.Term.ShouldBe("Spring");
    }

    [Fact]
    public void End_date_may_equal_the_start_date()
    {
        var offering = Create(end: Start);

        offering.EndDate.ShouldBe(Start);
    }

    [Fact]
    public void End_date_before_the_start_date_is_rejected()
    {
        var ex = Should.Throw<DomainException>(() => Create(end: Start.AddDays(-1)));

        ex.Code.ShouldBe("offering.end_before_start");
    }

    [Fact]
    public void Reschedule_checks_the_dates_and_keeps_the_old_ones_on_failure()
    {
        var offering = Create();
        var oldEnd = offering.EndDate;

        Should.Throw<DomainException>(() => offering.Reschedule(Start, Start.AddDays(-5)));

        offering.EndDate.ShouldBe(oldEnd);
        offering.Reschedule(Start.AddDays(1), Start.AddDays(30));
        offering.StartDate.ShouldBe(Start.AddDays(1));
    }

    [Theory]
    [InlineData("2025/26")]
    [InlineData("2099/00")]
    [InlineData("1999/00")]
    public void Valid_academic_years(string year) => Create(year).AcademicYear.ShouldBe(year);

    [Theory]
    [InlineData("2025/27")]
    [InlineData("2025-26")]
    [InlineData("25/26")]
    [InlineData("2025/2026")]
    [InlineData("abcd/ef")]
    [InlineData("")]
    public void Invalid_academic_years_are_rejected(string year)
    {
        var ex = Should.Throw<DomainException>(() => Create(year));

        ex.Code.ShouldBe("offering.academic_year_invalid");
    }

    [Fact]
    public void Term_is_limited_to_ten_characters()
    {
        Should.Throw<DomainException>(() =>
            CourseOffering.Create(TestData.Id(), TestData.Id(), "2025/26", "Much too long", Start, Start));
    }

    [Theory]
    [InlineData("2025/26", true)]
    [InlineData(" 2025/26 ", true)]
    [InlineData("2099/00", true)]
    [InlineData("2025/27", false)]
    [InlineData("2025/25", false)]
    [InlineData("25/26", false)]
    [InlineData("2025-26", false)]
    [InlineData("abcd/ef", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidAcademicYear_accepts_only_consecutive_years(string? value, bool expected) =>
        CourseOffering.IsValidAcademicYear(value).ShouldBe(expected);
}
