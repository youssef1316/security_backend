namespace SecureLearn.Application.Features.Courses;

/// <summary>An offering with its course code and title (what a director needs to pick it in a list).</summary>
public sealed record OfferingDto(
    Guid Id,
    Guid CourseId,
    string CourseCode,
    string CourseTitle,
    string AcademicYear,
    string Term,
    DateOnly StartDate,
    DateOnly EndDate);
