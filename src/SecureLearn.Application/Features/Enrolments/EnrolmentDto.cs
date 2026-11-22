namespace SecureLearn.Application.Features.Enrolments;

/// <summary>A student's place on an offering: name, university id and status. No email, no account state.</summary>
public sealed record EnrolmentDto(
    Guid Id,
    Guid OfferingId,
    Guid StudentId,
    string FullName,
    string? UniversityId,
    string Status,
    DateTimeOffset EnrolledAt);
