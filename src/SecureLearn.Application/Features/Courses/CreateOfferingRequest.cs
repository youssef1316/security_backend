namespace SecureLearn.Application.Features.Courses;

/// <summary>
/// Body of <c>POST /api/courses/{courseId}/offerings</c>. The director is always the signed-in user (never sent).
/// <c>AcademicYear</c> is <c>YYYY/YY</c> with consecutive years (2025/26); <c>Term</c> is <c>Semester 1</c> or <c>Semester 2</c>
/// and fixes the dates (the client cannot send dates). <c>PassingGrade</c> (0 to 100) is optional and defaults to 50.
/// </summary>
public sealed record CreateOfferingRequest(string? AcademicYear, string? Term, decimal? PassingGrade = null);
