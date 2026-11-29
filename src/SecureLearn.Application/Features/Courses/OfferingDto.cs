namespace SecureLearn.Application.Features.Courses;

/// <summary>
/// An offering with its course code and title (what a director needs to pick it in a list). The dates are calculated from the
/// semester; <c>Weeks</c> are the weekly segments, <c>PassingGrade</c> the percent of the course total needed to complete.
/// </summary>
public sealed record OfferingDto(
    Guid Id,
    Guid CourseId,
    string CourseCode,
    string CourseTitle,
    string AcademicYear,
    string Term,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal PassingGrade,
    int WeekCount,
    IReadOnlyList<OfferingWeekDto> Weeks);
