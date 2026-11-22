using SecureLearn.Domain.Common;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Entities;

public sealed class Assignment : IHasTimestamps, ISoftDeletable
{
    public const int TitleMaxLength = 200;
    public const int InstructionsMaxLength = 8000;

    /// <summary>Largest value that fits numeric(5,2).</summary>
    public const decimal MaxMarkLimit = 999.99m;

    public Guid Id { get; private set; }
    public Guid OfferingId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string? Instructions { get; private set; }
    public DateTimeOffset DueAt { get; private set; }
    public decimal MaxMark { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    private Assignment()
    {
    }

    public static Assignment Create(Guid offeringId, string title, string? instructions, DateTimeOffset dueAt,
        decimal maxMark, Guid createdBy) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            OfferingId = Guard.NotEmpty(offeringId, "assignment.offering_invalid"),
            Title = Guard.Required(title, TitleMaxLength, "assignment.title_invalid"),
            Instructions = Guard.Optional(instructions, InstructionsMaxLength, "assignment.instructions_invalid"),
            DueAt = EnsureDueAt(dueAt),
            MaxMark = EnsureMaxMark(maxMark),
            CreatedBy = Guard.NotEmpty(createdBy, "assignment.created_by_invalid")
        };

    public void Update(string title, string? instructions, DateTimeOffset dueAt, decimal maxMark)
    {
        Title = Guard.Required(title, TitleMaxLength, "assignment.title_invalid");
        Instructions = Guard.Optional(instructions, InstructionsMaxLength, "assignment.instructions_invalid");
        DueAt = EnsureDueAt(dueAt);
        MaxMark = EnsureMaxMark(maxMark);
    }

    /// <summary>A submission is late when it arrives after the due date. The server clock decides, never the client.</summary>
    public bool IsLate(DateTimeOffset submittedAt) => submittedAt > DueAt;

    public void MarkDeleted(DateTimeOffset now) => DeletedAt ??= now;

    private static DateTimeOffset EnsureDueAt(DateTimeOffset dueAt) =>
        dueAt == default ? throw new DomainException("assignment.due_at_invalid") : dueAt;

    private static decimal EnsureMaxMark(decimal maxMark) =>
        maxMark is <= 0 or > MaxMarkLimit || decimal.Round(maxMark, 2) != maxMark
            ? throw new DomainException("assignment.max_mark_invalid")
            : maxMark;
}
