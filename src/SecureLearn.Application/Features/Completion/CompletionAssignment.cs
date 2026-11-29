namespace SecureLearn.Application.Features.Completion;

/// <summary>A graded assignment of an offering: id, mark ceiling and weight.</summary>
public sealed record CompletionAssignment(Guid Id, decimal MaxMark, decimal WeightPercent);
