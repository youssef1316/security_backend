namespace SecureLearn.Application.Features.Gradebook;

/// <summary>One cell: the student's state for one assignment. <paramref name="Mark"/> is only set for Published and Draft.</summary>
public sealed record GradebookCellDto(Guid AssignmentId, GradebookCellState State, decimal? Mark);
