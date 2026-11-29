using SecureLearn.Application.Features.Courses;

namespace SecureLearn.Application.Features.MyOfferings;

/// <summary>
/// One of the student's offerings. <c>EnrolmentStatus</c> is <c>active</c> or <c>completed</c> (completed automatically once the
/// semester is over, every graded assignment is published and the total reaches <c>PassingGrade</c>). <c>ReadOnly</c> is true for a
/// completed enrolment (D43): the content can be read, nothing else.
/// </summary>
public sealed record StudentOfferingDto(
    Guid OfferingId,
    Guid CourseId,
    string CourseCode,
    string CourseTitle,
    string AcademicYear,
    string Term,
    DateOnly StartDate,
    DateOnly EndDate,
    string EnrolmentStatus,
    bool ReadOnly,
    decimal PassingGrade,
    int WeekCount,
    IReadOnlyList<OfferingWeekDto> Weeks);
