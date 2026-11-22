namespace SecureLearn.Application.Features.Grades;

/// <summary>Body of <c>PUT .../grade</c> (a draft). The range (0 to the assignment's maximum) and the 2 decimals are checked by the domain.</summary>
public sealed record AssignGradeRequest(decimal? Mark, string? Feedback);
