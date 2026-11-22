using SecureLearn.Domain.Common;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Entities;

/// <summary>A student's uploaded work. Never soft-deleted and never edited after creation.</summary>
public sealed class Submission
{
    public const int StorageKeyMaxLength = 300;
    public const int OriginalFilenameMaxLength = 255;
    public const int ContentTypeMaxLength = 100;

    public Guid Id { get; private set; }
    public Guid AssignmentId { get; private set; }
    public Guid StudentId { get; private set; }
    public int AttemptNo { get; private set; }
    public string StorageKey { get; private set; } = string.Empty;

    /// <summary>The name the student's browser sent. Display only: never used in a file path.</summary>
    public string OriginalFilename { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public string Sha256 { get; private set; } = string.Empty;
    public DateTimeOffset SubmittedAt { get; private set; }
    public bool IsLate { get; private set; }

    private Submission()
    {
    }

    /// <param name="dueAt">The assignment's due date; <c>IsLate</c> is computed here from the server time <paramref name="submittedAt"/>.</param>
    public static Submission Create(Guid assignmentId, Guid studentId, int attemptNo, string storageKey,
        string originalFilename, string contentType, long sizeBytes, string sha256,
        DateTimeOffset submittedAt, DateTimeOffset dueAt) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            AssignmentId = Guard.NotEmpty(assignmentId, "submission.assignment_invalid"),
            StudentId = Guard.NotEmpty(studentId, "submission.student_invalid"),
            AttemptNo = attemptNo >= 1 ? attemptNo : throw new DomainException("submission.attempt_invalid"),
            StorageKey = Guard.Required(storageKey, StorageKeyMaxLength, "submission.storage_key_invalid"),
            OriginalFilename = Guard.Required(originalFilename, OriginalFilenameMaxLength, "submission.filename_invalid"),
            ContentType = Guard.Required(contentType, ContentTypeMaxLength, "submission.content_type_invalid"),
            SizeBytes = sizeBytes > 0 ? sizeBytes : throw new DomainException("submission.size_invalid"),
            Sha256 = Guard.Sha256Hex(sha256, "submission.sha256_invalid"),
            SubmittedAt = submittedAt,
            IsLate = submittedAt > dueAt
        };
}
