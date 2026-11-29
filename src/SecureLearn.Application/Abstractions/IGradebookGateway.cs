using SecureLearn.Application.Features.Gradebook;

namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Read-only port for the gradebook. Everything is scoped by the offering id (another offering's rows can never appear).
/// </summary>
public interface IGradebookGateway
{
    /// <summary>
    /// The facts for one page of the gradebook, or null when the offering does not exist. Students: ACTIVE and COMPLETED enrolments
    /// only (not withdrawn), by surname then first name, paged. Assignments: not deleted, by due date then title. Marks: the LATEST submission of each
    /// listed student per assignment, with its grade. When <paramref name="includeDrafts"/> is false a DRAFT grade is not selected
    /// at all (the submission then simply has no grade).
    /// </summary>
    Task<GradebookData?> GetAsync(Guid offeringId, bool includeDrafts, int page, int pageSize, CancellationToken cancellationToken);
}
