using System.Globalization;
using SecureLearn.Domain.Common;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Entities;

/// <summary>One run of a course in an academic year and term, led by a Course Director.</summary>
public sealed class CourseOffering
{
    public const int AcademicYearLength = 7;
    public const int TermMaxLength = 10;

    public Guid Id { get; private set; }
    public Guid CourseId { get; private set; }
    public Guid CourseDirectorId { get; private set; }

    /// <summary>Format <c>YYYY/YY</c>, e.g. <c>2025/26</c>.</summary>
    public string AcademicYear { get; private set; } = string.Empty;

    public string Term { get; private set; } = string.Empty;
    public DateOnly StartDate { get; private set; }
    public DateOnly EndDate { get; private set; }

    private CourseOffering()
    {
    }

    public static CourseOffering Create(Guid courseId, Guid courseDirectorId, string academicYear, string term,
        DateOnly startDate, DateOnly endDate)
    {
        EnsureDates(startDate, endDate);
        return new CourseOffering
        {
            Id = Guid.CreateVersion7(),
            CourseId = Guard.NotEmpty(courseId, "offering.course_invalid"),
            CourseDirectorId = Guard.NotEmpty(courseDirectorId, "offering.director_invalid"),
            AcademicYear = EnsureAcademicYear(academicYear),
            Term = Guard.Required(term, TermMaxLength, "offering.term_invalid"),
            StartDate = startDate,
            EndDate = endDate
        };
    }

    public void Reschedule(DateOnly startDate, DateOnly endDate)
    {
        EnsureDates(startDate, endDate);
        StartDate = startDate;
        EndDate = endDate;
    }

    public void ChangeDirector(Guid courseDirectorId) =>
        CourseDirectorId = Guard.NotEmpty(courseDirectorId, "offering.director_invalid");

    /// <summary>The end date may equal the start date but never be before it.</summary>
    private static void EnsureDates(DateOnly start, DateOnly end)
    {
        if (end < start)
        {
            throw new DomainException("offering.end_before_start");
        }
    }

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
