namespace SecureLearn.Application.Features.Courses;

/// <summary>
/// Body of <c>POST /api/courses/{courseId}/offerings</c>. The director is always the signed-in user (never sent).
/// <c>AcademicYear</c> is <c>YYYY/YY</c> with consecutive years (2025/26); dates are ISO <c>yyyy-MM-dd</c>.
/// </summary>
public sealed record CreateOfferingRequest(string? AcademicYear, string? Term, DateOnly? StartDate, DateOnly? EndDate);
