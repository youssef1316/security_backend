using SecureLearn.Domain.Common;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Tests.Entities;

public sealed class SemesterTests
{
    [Fact]
    public void There_are_exactly_two_semesters_and_twelve_weeks()
    {
        Semester.All.ShouldBe(["Semester 1", "Semester 2"]);
        Semester.WeekCount.ShouldBe(12);
    }

    [Theory]
    [InlineData("Semester 1", true)]
    [InlineData("Semester 2", true)]
    [InlineData("Semester 3", false)]
    [InlineData("semester 1", false)]
    [InlineData("Term 1", false)]
    [InlineData(null, false)]
    public void IsValid_is_an_exact_allow_list(string? term, bool expected) => Semester.IsValid(term).ShouldBe(expected);

    [Theory]
    [InlineData(1, true)]
    [InlineData(12, true)]
    [InlineData(0, false)]
    [InlineData(13, false)]
    [InlineData(-1, false)]
    public void Weeks_run_from_1_to_12(int week, bool expected) => Semester.IsValidWeek(week).ShouldBe(expected);

    [Fact]
    public void Dates_refuse_a_bad_year_or_term_with_a_stable_code()
    {
        Should.Throw<DomainException>(() => Semester.Dates("2026/28", Semester.Semester1)).Code.ShouldBe("offering.academic_year_invalid");
        Should.Throw<DomainException>(() => Semester.Dates("2026/27", "Summer")).Code.ShouldBe("offering.term_invalid");
    }
}
