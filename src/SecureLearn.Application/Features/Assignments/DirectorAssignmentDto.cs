namespace SecureLearn.Application.Features.Assignments;

/// <summary>
/// The Course Director's view of an assignment (D98): just enough to open its submissions and know the mark ceiling.
/// Deliberately has NO <c>Instructions</c> (course content, which a Course Director may not see, separation of duties).
/// </summary>
public sealed record DirectorAssignmentDto(
    Guid Id,
    Guid OfferingId,
    string Title,
    DateTimeOffset DueAt,
    decimal MaxMark);
