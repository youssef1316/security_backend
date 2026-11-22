namespace SecureLearn.Application.Features.Grades;

/// <summary>
/// Body of <c>PATCH .../grade</c> (Course Director). Only the fields that are present change: a missing <c>mark</c> keeps the
/// mark, a missing <c>feedback</c> keeps the feedback, an empty <c>feedback</c> clears it. At least one field is required.
/// </summary>
public sealed record EditGradeRequest(decimal? Mark, string? Feedback);
