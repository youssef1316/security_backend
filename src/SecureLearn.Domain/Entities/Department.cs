using SecureLearn.Domain.Common;

namespace SecureLearn.Domain.Entities;

public sealed class Department : ISoftDeletable
{
    public const int CodeMaxLength = 10;
    public const int NameMaxLength = 150;
    public const int FacultyMaxLength = 150;

    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Faculty { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    private Department()
    {
    }

    public static Department Create(string code, string name, string faculty, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            Code = Guard.Required(code, CodeMaxLength, "department.code_invalid"),
            Name = Guard.Required(name, NameMaxLength, "department.name_invalid"),
            Faculty = Guard.Required(faculty, FacultyMaxLength, "department.faculty_invalid"),
            CreatedAt = now
        };

    public void Rename(string name, string faculty)
    {
        Name = Guard.Required(name, NameMaxLength, "department.name_invalid");
        Faculty = Guard.Required(faculty, FacultyMaxLength, "department.faculty_invalid");
    }

    public void MarkDeleted(DateTimeOffset now) => DeletedAt ??= now;
}
