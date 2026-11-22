namespace SecureLearn.Application.Features.Courses;

/// <summary>
/// Body of <c>POST /api/courses</c>. Only client-settable fields: the creator (= the signed-in Course Director) and the
/// id are never taken from the body. <c>ProgrammeId</c> is optional and must belong to <c>DepartmentId</c>.
/// </summary>
public sealed record CreateCourseRequest(
    string? Code,
    string? Title,
    int? Credits,
    string? Description,
    Guid? DepartmentId,
    Guid? ProgrammeId);
