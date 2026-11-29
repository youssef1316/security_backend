using System.Globalization;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Common;

/// <summary>
/// The two fixed semesters of an academic year. Dates are CALCULATED, never typed in:
/// <c>Semester 1</c> = 15 Sep to 15 Dec of the first year of "2026/27" (2026), <c>Semester 2</c> = 15 Jan to 15 Apr of the
/// second year (2027). Every offering has <see cref="WeekCount"/> weekly segments counted from its start date.
/// </summary>
public static class Semester
{
    public const string Semester1 = "Semester 1";
    public const string Semester2 = "Semester 2";

    /// <summary>Number of weekly segments of an offering (course content can be filed under week 1 to this number).</summary>
    public const int WeekCount = 12;

    private static readonly string[] AllTerms = [Semester1, Semester2];

    public static IReadOnlyList<string> All => AllTerms;

    public static bool IsValid(string? term) => term is not null && AllTerms.Contains(term, StringComparer.Ordinal);

    /// <summary>
    /// Start and end date of a term in an academic year (<c>YYYY/YY</c>). Throws <see cref="DomainException"/>
    /// (<c>offering.academic_year_invalid</c> / <c>offering.term_invalid</c>) when either is not valid.
    /// </summary>
    public static (DateOnly Start, DateOnly End) Dates(string? academicYear, string? term)
    {
        if (!Entities.CourseOffering.IsValidAcademicYear(academicYear))
        {
            throw new DomainException("offering.academic_year_invalid");
        }

        var first = int.Parse(academicYear!.Trim().AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture);
        return term switch
        {
            Semester1 => (new DateOnly(first, 9, 15), new DateOnly(first, 12, 15)),
            Semester2 => (new DateOnly(first + 1, 1, 15), new DateOnly(first + 1, 4, 15)),
            _ => throw new DomainException("offering.term_invalid"),
        };
    }

    /// <summary>True for a week number from 1 to <see cref="WeekCount"/>.</summary>
    public static bool IsValidWeek(int weekNumber) => weekNumber is >= 1 and <= WeekCount;
}
