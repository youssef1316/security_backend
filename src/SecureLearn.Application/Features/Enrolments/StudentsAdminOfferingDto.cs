namespace SecureLearn.Application.Features.Enrolments;

/// <summary>What a Students Admin sees of an offering: code, title, year, term. No dates, no director, no content.</summary>
public sealed record StudentsAdminOfferingDto(Guid Id, string CourseCode, string CourseTitle, string AcademicYear, string Term);
