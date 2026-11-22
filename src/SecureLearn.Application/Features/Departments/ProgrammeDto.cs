namespace SecureLearn.Application.Features.Departments;

/// <summary>A programme as the Flutter form needs it: id, code, name.</summary>
public sealed record ProgrammeDto(Guid Id, string Code, string Name);
