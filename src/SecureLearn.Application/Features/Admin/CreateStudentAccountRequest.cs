namespace SecureLearn.Application.Features.Admin;

/// <summary>
/// Students Admin: client-settable fields of a new STUDENT account. There is deliberately no role field: the server always
/// gives the global Student marker, and a <c>role</c> sent anyway is ignored (it is never bound).
/// </summary>
public sealed record CreateStudentAccountRequest(string? Email, string? FullName, string? UniversityId, Guid? DepartmentId);
