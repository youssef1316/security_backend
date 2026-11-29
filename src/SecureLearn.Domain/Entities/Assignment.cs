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

    /// <summary>The weekly segment (1 to <see cref="Semester.WeekCount"/>) the assignment belongs to; null = "General".</summary>
    public int? WeekNumber { get; private set; }

    /// <summary>True when the assignment counts towards the course total (<see cref="WeightPercent"/>). Ungraded ones never count.</summary>
    public bool IsGraded { get; private set; }

    /// <summary>Share of the course total, in percent (greater than 0, at most 100). Required when graded, null otherwise.</summary>
    public decimal? WeightPercent { get; private set; }

    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    private Assignment()
    {
    }

    public static Assignment Create(Guid offeringId, string title, string? instructions, DateTimeOffset dueAt,
        decimal maxMark, Guid createdBy, int? weekNumber = null, bool isGraded = false, decimal? weightPercent = null) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            OfferingId = Guard.NotEmpty(offeringId, "assignment.offering_invalid"),
            Title = Guard.Required(title, TitleMaxLength, "assignment.title_invalid"),
            Instructions = Guard.Optional(instructions, InstructionsMaxLength, "assignment.instructions_invalid"),
            DueAt = EnsureDueAt(dueAt),
            MaxMark = EnsureMaxMark(maxMark),
            WeekNumber = EnsureWeek(weekNumber),
            IsGraded = isGraded,
            WeightPercent = EnsureWeight(isGraded, weightPercent),
            CreatedBy = Guard.NotEmpty(createdBy, "assignment.created_by_invalid")
        };

    public void Update(string title, string? instructions, DateTimeOffset dueAt, decimal maxMark,
        int? weekNumber = null, bool isGraded = false, decimal? weightPercent = null)
    {
        Title = Guard.Required(title, TitleMaxLength, "assignment.title_invalid");
        Instructions = Guard.Optional(instructions, InstructionsMaxLength, "assignment.instructions_invalid");
        DueAt = EnsureDueAt(dueAt);
        MaxMark = EnsureMaxMark(maxMark);
        WeekNumber = EnsureWeek(weekNumber);
        IsGraded = isGraded;
        WeightPercent = EnsureWeight(isGraded, weightPercent);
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

    private static int? EnsureWeek(int? weekNumber) =>
        weekNumber is { } week && !Semester.IsValidWeek(week) ? throw new DomainException("assignment.week_invalid") : weekNumber;

    /// <summary>Graded: a weight above 0 and at most 100 with 2 decimals (numeric(5,2)). Ungraded: no weight at all.</summary>
    private static decimal? EnsureWeight(bool isGraded, decimal? weightPercent)
    {
        if (!isGraded)
        {
            return weightPercent is null ? null : throw new DomainException("assignment.weight_invalid");
        }

        return weightPercent is > 0 and <= 100 && decimal.Round(weightPercent.Value, 2) == weightPercent
            ? weightPercent
            : throw new DomainException("assignment.weight_invalid");
    }
}
