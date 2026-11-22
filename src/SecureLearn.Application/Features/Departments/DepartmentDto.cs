namespace SecureLearn.Application.Features.Departments;

/// <summary>A department with its programmes: id, code, name only (no faculty, level, dates or soft-delete state).</summary>
public sealed record DepartmentDto(Guid Id, string Code, string Name, IReadOnlyList<ProgrammeDto> Programmes);
