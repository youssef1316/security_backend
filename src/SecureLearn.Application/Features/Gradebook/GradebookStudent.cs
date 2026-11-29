namespace SecureLearn.Application.Features.Gradebook;

/// <summary>A student listed in the gradebook (identity only; the marks come separately).</summary>
public sealed record GradebookStudent(Guid StudentId, string DisplayName);
