namespace SecureLearn.Application.Features.Courses;

/// <summary>A course as returned after creation. No internal fields beyond ids.</summary>
public sealed record CourseDto(
    Guid Id,
    Guid DepartmentId,
    Guid? ProgrammeId,
    string Code,
    string Title,
    int Credits,
    string? Description);
