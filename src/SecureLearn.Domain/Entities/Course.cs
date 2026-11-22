using SecureLearn.Domain.Common;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Entities;

public sealed class Course : IHasTimestamps, ISoftDeletable
{
    public const int CodeMaxLength = 20;
    public const int TitleMaxLength = 200;
    public const int DescriptionMaxLength = 4000;
    public const short MinCredits = 1;
    public const short MaxCredits = 120;

    public Guid Id { get; private set; }
    public Guid DepartmentId { get; private set; }
    public Guid? ProgrammeId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public short Credits { get; private set; }
    public string? Description { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    private Course()
    {
    }

    public static Course Create(Guid departmentId, Guid? programmeId, string code, string title, short credits,
        string? description, Guid createdBy) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            DepartmentId = Guard.NotEmpty(departmentId, "course.department_invalid"),
            ProgrammeId = programmeId is null ? null : Guard.NotEmpty(programmeId.Value, "course.programme_invalid"),
            Code = Guard.Required(code, CodeMaxLength, "course.code_invalid"),
            Title = Guard.Required(title, TitleMaxLength, "course.title_invalid"),
            Credits = EnsureCredits(credits),
            Description = Guard.Optional(description, DescriptionMaxLength, "course.description_invalid"),
            CreatedBy = Guard.NotEmpty(createdBy, "course.created_by_invalid")
        };

    public void Update(string title, short credits, string? description)
    {
        Title = Guard.Required(title, TitleMaxLength, "course.title_invalid");
        Credits = EnsureCredits(credits);
        Description = Guard.Optional(description, DescriptionMaxLength, "course.description_invalid");
    }

    public void MarkDeleted(DateTimeOffset now) => DeletedAt ??= now;

    private static short EnsureCredits(short credits) =>
        credits is < MinCredits or > MaxCredits ? throw new DomainException("course.credits_out_of_range") : credits;
}
