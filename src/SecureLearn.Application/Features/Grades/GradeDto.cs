namespace SecureLearn.Application.Features.Grades;

/// <summary>
/// A grade as STAFF see it (drafts included). <see cref="Etag"/> is the quoted version of the row (PostgreSQL <c>xmin</c>): the
/// Course Director sends it back as <c>If-Match</c> when editing a published grade. Never sent to students.
/// </summary>
public sealed record GradeDto(
    Guid Id,
    Guid SubmissionId,
    decimal Mark,
    string? Feedback,
    string Status,
    Guid GradedBy,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ReleasedAt,
    string Etag);
