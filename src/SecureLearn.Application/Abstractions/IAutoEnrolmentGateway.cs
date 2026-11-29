namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Port for the automatic enrolment by department (D109). Bulk read queries only: they answer "who may be enrolled" with
/// the SAME rules as a Students Admin enrolment (D68 student standing, D70 no staff / director row, one row per student and
/// offering, any status). Nothing is written here: the rows are added through <see cref="IEnrolmentGateway.AddEnrolment"/>
/// and saved by the calling use case. Implemented in Infrastructure.
/// </summary>
public interface IAutoEnrolmentGateway
{
    /// <summary>
    /// Ids of the students to enrol into ONE offering: <c>users.department_id</c> is the department, active, not deleted,
    /// a valid global Student role and no Students Admin / System Admin role, NO enrolment row (any status) on the offering,
    /// NO valid course-scope TA / Lecturer / CourseDirector row on it, and not <paramref name="excludedUserId"/> (the director
    /// of an offering that is not saved yet). Ordered by id.
    /// </summary>
    Task<IReadOnlyList<Guid>> ListEligibleStudentIdsAsync(Guid departmentId, Guid offeringId, Guid excludedUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Of the given offerings, the ones where the student has NO enrolment row (any status) and NO valid course-scope
    /// TA / Lecturer / CourseDirector row. Ordered by id.
    /// </summary>
    Task<IReadOnlyList<Guid>> ListOfferingsWithoutMembershipAsync(Guid studentId, IReadOnlyCollection<Guid> offeringIds, CancellationToken cancellationToken);
}
