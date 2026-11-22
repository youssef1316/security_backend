namespace SecureLearn.Application.Features.Assignments;

public sealed record AssignmentDto(
    Guid Id,
    Guid OfferingId,
    string Title,
    string? Instructions,
    DateTimeOffset DueAt,
    decimal MaxMark,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
