using SecureLearn.Domain.Common;
using SecureLearn.Domain.Enums;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Entities;

/// <summary>
/// The mark for one submission (one grade per submission). Never soft-deleted.
/// A grade starts as a draft; only a Lecturer publishes it. <see cref="Version"/> is PostgreSQL's <c>xmin</c>
/// and detects two people saving at once.
/// </summary>
public sealed class Grade
{
    public const int FeedbackMaxLength = 4000;

    public Guid Id { get; private set; }
    public Guid SubmissionId { get; private set; }
    public Guid GradedBy { get; private set; }
    public decimal Mark { get; private set; }
    public string? Feedback { get; private set; }
    public GradeStatus Status { get; private set; }
    public Guid? PublishedBy { get; private set; }
    public DateTimeOffset? ReleasedAt { get; private set; }
    public Guid UpdatedBy { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Mapped to the PostgreSQL <c>xmin</c> system column (optimistic concurrency token).</summary>
    public uint Version { get; private set; }

    public bool IsPublished => Status == GradeStatus.Published;

    private Grade()
    {
    }

    public static Grade Assign(Guid submissionId, Guid graderId, decimal mark, decimal maxMark, string? feedback,
        DateTimeOffset now)
    {
        EnsureMarkInRange(mark, maxMark);
        return new Grade
        {
            Id = Guid.CreateVersion7(),
            SubmissionId = Guard.NotEmpty(submissionId, "grade.submission_invalid"),
            GradedBy = Guard.NotEmpty(graderId, "grade.grader_invalid"),
            Mark = mark,
            Feedback = Guard.Optional(feedback, FeedbackMaxLength, "grade.feedback_invalid"),
            Status = GradeStatus.Draft,
            UpdatedBy = graderId,
            UpdatedAt = now
        };
    }

    /// <summary>
    /// Changes the mark and feedback. The domain allows it in any status; who may edit a published grade
    /// (only the Course Director) is decided by the service.
    /// </summary>
    public void Edit(Guid editorId, decimal mark, decimal maxMark, string? feedback, DateTimeOffset now)
    {
        EnsureMarkInRange(mark, maxMark);
        var cleanFeedback = Guard.Optional(feedback, FeedbackMaxLength, "grade.feedback_invalid");
        Mark = mark;
        Feedback = cleanFeedback;
        UpdatedBy = Guard.NotEmpty(editorId, "grade.editor_invalid");
        UpdatedAt = now;
    }

    public void Publish(Guid lecturerId, DateTimeOffset now)
    {
        if (Status == GradeStatus.Published)
        {
            throw new DomainException("grade.already_published");
        }

        Status = GradeStatus.Published;
        PublishedBy = Guard.NotEmpty(lecturerId, "grade.publisher_invalid");
        ReleasedAt = now;
        UpdatedBy = lecturerId;
        UpdatedAt = now;
    }

    // A mark must be 0..maxMark and have at most 2 decimals (the column is numeric(5,2)).
    private static void EnsureMarkInRange(decimal mark, decimal maxMark)
    {
        if (mark < 0 || mark > maxMark)
        {
            throw new DomainException("grade.mark_out_of_range");
        }

        if (decimal.Round(mark, 2) != mark)
        {
            throw new DomainException("grade.mark_precision");
        }
    }
}
