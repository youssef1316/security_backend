namespace SecureLearn.Application.Features.Completion;

/// <summary>What the completion check needs to know about an offering (its course is not deleted).</summary>
public sealed record CompletionOffering(Guid Id, DateOnly EndDate, decimal PassingGrade);
