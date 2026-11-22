using SecureLearn.Domain.Common;
using SecureLearn.Domain.Enums;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Entities;

public sealed class Programme : IHasTimestamps, ISoftDeletable
{
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 200;

    public Guid Id { get; private set; }
    public Guid DepartmentId { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public ProgrammeLevel Level { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    private Programme()
    {
    }

    public static Programme Create(Guid departmentId, string code, string name, ProgrammeLevel level) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            DepartmentId = Guard.NotEmpty(departmentId, "programme.department_invalid"),
            Code = Guard.Required(code, CodeMaxLength, "programme.code_invalid"),
            Name = Guard.Required(name, NameMaxLength, "programme.name_invalid"),
            Level = EnsureLevel(level)
        };

    public void Update(string name, ProgrammeLevel level)
    {
        Name = Guard.Required(name, NameMaxLength, "programme.name_invalid");
        Level = EnsureLevel(level);
    }

    public void MarkDeleted(DateTimeOffset now) => DeletedAt ??= now;

    private static ProgrammeLevel EnsureLevel(ProgrammeLevel level) =>
        Enum.IsDefined(level) ? level : throw new DomainException("programme.level_invalid");
}
