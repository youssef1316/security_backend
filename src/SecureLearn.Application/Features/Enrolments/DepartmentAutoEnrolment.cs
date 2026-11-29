using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Enrolments;

/// <summary>
/// The ONE place that decides who is enrolled automatically by department (D109). Used by: a new offering (Course Director
/// route), a new student account with a department (System Admin and Students Admin routes), a student whose department
/// changes, and a deactivated student who is reactivated.
/// <para>The rule: an ACTIVE student (not deleted, valid global Student role) whose profile department is the course's
/// department is enrolled in every ACTIVE offering of that department. "Active" is the D103 meaning: the course is not deleted
/// and <c>end_date &gt;= today</c> (UTC). Never enrolled, silently skipped: anyone with ANY enrolment row on the offering (so a
/// student the Students Admin withdrew is not added back), anyone who is TA / Lecturer / CourseDirector of it (D44 / D70) and
/// anyone without a department. A skip is never an error: the parent operation always goes on.</para>
/// <para>The methods only change tracked state (enrolment rows and audit rows) and take the per-offering lock (D59) themselves,
/// so they need an open transaction. The caller saves ONCE. Existing enrolments are never touched.</para>
/// </summary>
public sealed class DepartmentAutoEnrolment(
    IAutoEnrolmentGateway gateway,
    IOfferingHandoverGateway offerings,
    IEnrolmentGateway enrolments,
    IAuditLogger audit,
    IClock clock)
{
    /// <summary>Value of the <c>source</c> field in the audit row of an automatic enrolment.</summary>
    public const string Source = "auto_department";

    /// <summary>
    /// Trigger "offering created": enrols the department's students into the new (not yet saved) offering, unless it has already
    /// ended. <paramref name="directorId"/> is its director, who is never enrolled (his course-scope row is not saved yet).
    /// Returns the ids enrolled, sorted.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> EnrolDepartmentIntoNewOfferingAsync(
        Guid offeringId, DateOnly offeringEndDate, Guid departmentId, Guid directorId, Guid actorId, CancellationToken cancellationToken)
    {
        if (offeringEndDate < Today())
        {
            return []; // an ended offering is not "active"
        }

        // The lock first (D59, same key as staff assignment and manual enrolment), then the queries that rely on it.
        await offerings.LockOfferingsAsync([offeringId], cancellationToken);
        var studentIds = await gateway.ListEligibleStudentIdsAsync(departmentId, offeringId, directorId, cancellationToken);
        foreach (var studentId in studentIds)
        {
            Enrol(studentId, offeringId, departmentId, actorId);
        }

        return studentIds;
    }

    /// <summary>
    /// Triggers "student created with a department", "department changed" and "student reactivated": enrols ONE student into
    /// the active offerings of <paramref name="departmentId"/> that they are not part of yet. <paramref name="isActive"/> is the
    /// account state AFTER the change in progress (it is not saved yet). <paramref name="studentRoleKnown"/> is true only for a
    /// brand-new account created with the Student role (its role row is not saved yet); otherwise the roles are read from the
    /// database. Returns the offering ids enrolled, sorted.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> EnrolStudentIntoDepartmentAsync(
        Guid studentId, Guid departmentId, bool isActive, bool studentRoleKnown, Guid actorId, CancellationToken cancellationToken)
    {
        if (!isActive)
        {
            return [];
        }

        if (!studentRoleKnown
            && !EnrolmentEligibility.HasStudentStanding(await enrolments.FindTargetAsync(studentId, cancellationToken)))
        {
            return []; // deleted, or not a student (a TA, a Students Admin ...)
        }

        if (!await offerings.DepartmentExistsAsync(departmentId, cancellationToken))
        {
            return [];
        }

        // Same "active offering" list as the D103 handover, then a person who directs one of them is left out of that one.
        var active = await offerings.ListActiveOfferingsAsync(departmentId, Today(), cancellationToken);
        var candidateIds = active.Where(o => o.CurrentDirectorId != studentId).Select(o => o.OfferingId).Order().ToArray();
        if (candidateIds.Length == 0)
        {
            return [];
        }

        // Lock every candidate (sorted, so concurrent runs cannot deadlock), THEN look at who is already part of it.
        await offerings.LockOfferingsAsync(candidateIds, cancellationToken);
        var free = await gateway.ListOfferingsWithoutMembershipAsync(studentId, candidateIds, cancellationToken);
        foreach (var offeringId in free)
        {
            Enrol(studentId, offeringId, departmentId, actorId);
        }

        return free;
    }

    // Same entity and status as a Students Admin enrolment; enrolled_by = the person whose action caused it.
    // One audit row per enrolment (student.assign, like the manual route) with source = auto_department.
    private void Enrol(Guid studentId, Guid offeringId, Guid departmentId, Guid actorId)
    {
        var enrolment = Enrolment.Enrol(studentId, offeringId, actorId, clock.UtcNow);
        enrolments.AddEnrolment(enrolment);
        audit.Add(new AuditEntry(
            AuditActions.StudentAssign, actorId, "enrolment", enrolment.Id.ToString(),
            new Dictionary<string, object?>
            {
                ["studentId"] = studentId,
                ["offeringId"] = offeringId,
                ["status"] = EnrolmentStatuses.ToText(enrolment.Status),
                ["source"] = Source,
                ["departmentId"] = departmentId,
            }));
    }

    private DateOnly Today() => DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
}
