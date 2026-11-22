namespace SecureLearn.Application.Features.MyOfferings;

/// <summary>One offering the caller teaches, with the role(s) they hold on it right now (TA, Lecturer).</summary>
public sealed record StaffOfferingDto(
    Guid OfferingId,
    Guid CourseId,
    string CourseCode,
    string CourseTitle,
    string AcademicYear,
    string Term,
    DateOnly StartDate,
    DateOnly EndDate,
    IReadOnlyList<string> Roles);
