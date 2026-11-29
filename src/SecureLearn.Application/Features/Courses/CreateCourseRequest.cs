namespace SecureLearn.Application.Features.Courses;

/// <summary>
/// Body of <c>POST /api/courses</c>. Only client-settable fields: the creator (= the signed-in Course Director), the id and
/// the department are never taken from the body (the department is the director's own profile department).
/// <c>ProgrammeId</c> is optional and must belong to that department.
/// </summary>
public sealed record CreateCourseRequest(
    string? Code,
    string? Title,
    int? Credits,
    string? Description,
    Guid? ProgrammeId);
