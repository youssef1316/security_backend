namespace SecureLearn.Application.Features.Courses;

/// <summary>Body of <c>PATCH /api/director/offerings/{offeringId}/passing-grade</c>: the new pass mark in percent (0 to 100).</summary>
public sealed record UpdatePassingGradeRequest(decimal? PassingGrade);
