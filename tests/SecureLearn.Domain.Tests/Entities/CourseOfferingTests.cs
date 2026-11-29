using SecureLearn.Domain.Common;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Tests.Entities;

public sealed class CourseOfferingTests
{
    private static CourseOffering Create(string year = "2026/27", string term = Semester.Semester1) =>
        CourseOffering.Create(TestData.Id(), TestData.Id(), year, term);

    [Fact]
    public void Create_accepts_a_valid_offering_with_the_default_pass_mark_and_twelve_weeks()
    {
        var offering = Create();

        offering.AcademicYear.ShouldBe("2026/27");
        offering.Term.ShouldBe("Semester 1");
        offering.PassingGrade.ShouldBe(50m);
        offering.WeekCount.ShouldBe(12);
    }

    [Theory]
    [InlineData("2026/27", "Semester 1", "2026-09-15", "2026-12-15")]
    [InlineData("2026/27", "Semester 2", "2027-01-15", "2027-04-15")]
    [InlineData("2025/26", "Semester 1", "2025-09-15", "2025-12-15")]
    [InlineData("2025/26", "Semester 2", "2026-01-15", "2026-04-15")]
    [InlineData("2099/00", "Semester 2", "2100-01-15", "2100-04-15")]
    public void Dates_are_calculated_from_the_academic_year_and_the_semester(string year, string term, string start, string end)
    {
        var offering = Create(year, term);

        offering.StartDate.ShouldBe(DateOnly.Parse(start, System.Globalization.CultureInfo.InvariantCulture));
        offering.EndDate.ShouldBe(DateOnly.Parse(end, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("Term 1")]
    [InlineData("semester 1")]
    [InlineData("Semester 3")]
    [InlineData("Spring")]
    [InlineData("")]
    public void Only_the_two_fixed_semesters_are_accepted(string term)
    {
        var ex = Should.Throw<DomainException>(() => Create(term: term));

        ex.Code.ShouldBe("offering.term_invalid");
    }

    [Fact]
    public void Weeks_are_twelve_consecutive_seven_day_blocks_from_the_start_date()
    {
        var offering = Create();

        var weeks = offering.Weeks();

        weeks.Count.ShouldBe(12);
        weeks[0].ShouldBe(new WeekRange(1, new DateOnly(2026, 9, 15), new DateOnly(2026, 9, 21)));
        weeks[1].StartDate.ShouldBe(new DateOnly(2026, 9, 22));
        weeks[11].ShouldBe(new WeekRange(12, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 7)));
        for (var i = 1; i < weeks.Count; i++)
        {
            weeks[i].StartDate.ShouldBe(weeks[i - 1].EndDate.AddDays(1)); // no gap, no overlap
            weeks[i].Number.ShouldBe(i + 1);
        }

        weeks[^1].EndDate.ShouldBeLessThanOrEqualTo(offering.EndDate); // 12 weeks fit inside the semester
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    [InlineData(100)]
    [InlineData(66.67)]
    public void Passing_grade_accepts_0_to_100(double value)
    {
        var offering = Create();

        offering.SetPassingGrade((decimal)value);

        offering.PassingGrade.ShouldBe((decimal)value);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(100.01)]
    [InlineData(150)]
    [InlineData(33.333)] // more than 2 decimals does not fit numeric(5,2)
    public void Passing_grade_outside_0_to_100_is_rejected_and_keeps_the_old_value(double value)
    {
        var offering = Create();

        var ex = Should.Throw<DomainException>(() => offering.SetPassingGrade((decimal)value));

        ex.Code.ShouldBe("offering.passing_grade_invalid");
        offering.PassingGrade.ShouldBe(50m);
    }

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
