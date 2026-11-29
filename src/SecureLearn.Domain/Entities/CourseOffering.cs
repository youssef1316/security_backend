using System.Globalization;
using SecureLearn.Domain.Common;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Entities;

/// <summary>
/// One run of a course in an academic year and semester, led by a Course Director. The dates come from the semester
/// (<see cref="Semester"/>), so nobody types them; the offering is split into <see cref="WeekCount"/> weekly segments.
/// </summary>
public sealed class CourseOffering
{
    public const int AcademicYearLength = 7;
    public const int TermMaxLength = 10;

    /// <summary>Passing grade (percent of the course total) used when none is given.</summary>
    public const decimal DefaultPassingGrade = 50m;

    public Guid Id { get; private set; }
    public Guid CourseId { get; private set; }
    public Guid CourseDirectorId { get; private set; }

    /// <summary>Format <c>YYYY/YY</c>, e.g. <c>2025/26</c>.</summary>
    public string AcademicYear { get; private set; } = string.Empty;

    /// <summary><c>Semester 1</c> or <c>Semester 2</c> (see <see cref="Semester"/>).</summary>
    public string Term { get; private set; } = string.Empty;

    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }

    /// <summary>Number of weekly segments (always <see cref="Semester.WeekCount"/> for now; stored so it can change later).</summary>
    public int WeekCount { get; private set; } = Semester.WeekCount;

    /// <summary>Percent (0 to 100) of the course total a student needs to complete the course.</summary>
    public decimal PassingGrade { get; private set; } = DefaultPassingGrade;

    private CourseOffering()
    {
    }

    /// <summary>Dates are calculated from the academic year and the term; a term other than the two semesters is refused.</summary>
    public static CourseOffering Create(Guid courseId, Guid courseDirectorId, string academicYear, string term)
    {
        var year = EnsureAcademicYear(academicYear);
        var (start, end) = Semester.Dates(year, term?.Trim());
        return new CourseOffering
        {
            Id = Guid.CreateVersion7(),
            CourseId = Guard.NotEmpty(courseId, "offering.course_invalid"),
            CourseDirectorId = Guard.NotEmpty(courseDirectorId, "offering.director_invalid"),
            AcademicYear = year,
            Term = term!.Trim(),
            StartDate = start,
            EndDate = end,
            WeekCount = Semester.WeekCount,
            PassingGrade = DefaultPassingGrade
        };
    }

    /// <summary>Between 0 and 100 with at most 2 decimals (numeric(5,2)); anything else throws <c>offering.passing_grade_invalid</c>.</summary>
    public void SetPassingGrade(decimal passingGrade)
    {
        if (passingGrade is < 0 or > 100 || decimal.Round(passingGrade, 2) != passingGrade)
        {
            throw new DomainException("offering.passing_grade_invalid");
        }

        PassingGrade = passingGrade;
    }

    /// <summary>The weekly segments: week n is a 7-day block counted from the start date (both dates inclusive).</summary>
    public IReadOnlyList<WeekRange> Weeks() => WeeksFor(StartDate, WeekCount);

    /// <summary>Same as <see cref="Weeks"/> for a start date and week count read from the database.</summary>
    public static IReadOnlyList<WeekRange> WeeksFor(DateOnly startDate, int weekCount) =>
        [.. Enumerable.Range(1, weekCount).Select(n => new WeekRange(n, startDate.AddDays((n - 1) * 7), startDate.AddDays((n * 7) - 1)))];

    public void ChangeDirector(Guid courseDirectorId) =>
        CourseDirectorId = Guard.NotEmpty(courseDirectorId, "offering.director_invalid");

    /// <summary>True for consecutive years in the form <c>YYYY/YY</c> (2025/26; not 2025/27 or 25/26).</summary>
    public static bool IsValidAcademicYear(string? value)
    {
        var text = value?.Trim();
        return text is not null && text.Length == AcademicYearLength && text[4] == '/'
            && int.TryParse(text.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var first)
            && int.TryParse(text.AsSpan(5, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var second)
            && second == (first + 1) % 100;
    }

    private static string EnsureAcademicYear(string? value) =>
        IsValidAcademicYear(value) ? value!.Trim() : throw new DomainException("offering.academic_year_invalid");
}
