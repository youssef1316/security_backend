namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Port for the Course Director "handover" (D103): when the System Admin makes someone Course Director of a department,
/// every ACTIVE offering of that department moves to them. Implemented in Infrastructure.
/// <para>Writes only change tracked state and do NOT save: the service saves once, together with the audit rows.</para>
/// </summary>
public interface IOfferingHandoverGateway
{
    /// <summary>True when the department exists and is not soft-deleted.</summary>
    Task<bool> DepartmentExistsAsync(Guid departmentId, CancellationToken cancellationToken);

    /// <summary>
    /// The "active" offerings of the department: the course is not deleted, <c>courses.department_id</c> is the department
    /// and <c>end_date &gt;= today</c>. Ordered by offering id so the result is stable.
    /// </summary>
    Task<IReadOnlyList<HandoverOffering>> ListActiveOfferingsAsync(Guid departmentId, DateOnly today, CancellationToken cancellationToken);

    /// <summary>
    /// Takes the per-offering membership lock (the one behind D44 / D59) for each id, in a fixed order so two handovers cannot
    /// deadlock. Needs an open transaction.
    /// </summary>
    Task LockOfferingsAsync(IReadOnlyCollection<Guid> offeringIds, CancellationToken cancellationToken);

    /// <summary>True when the user has an active or completed enrolment on ANY of the offerings (a withdrawn one does not count, D44).</summary>
    Task<bool> HasLiveEnrolmentOnAnyAsync(Guid userId, IReadOnlyCollection<Guid> offeringIds, CancellationToken cancellationToken);

    /// <summary>
    /// Makes <paramref name="newDirectorId"/> the director of the offering: sets <c>course_director_id</c>, ends the previous
    /// director's valid course-scope CourseDirector row (when that is another user) and adds or reinstates the new director's
    /// row. False when the CourseDirector role is not seeded. Tracked, not saved.
    /// </summary>
    Task<bool> HandOverAsync(Guid offeringId, Guid newDirectorId, Guid assignedBy, CancellationToken cancellationToken);
}
