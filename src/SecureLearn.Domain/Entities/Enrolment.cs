using SecureLearn.Domain.Common;
using SecureLearn.Domain.Enums;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Entities;

/// <summary>A student's place on a course offering. One row per student and offering (the status changes, the row stays).</summary>
public sealed class Enrolment
{
    public Guid Id { get; private set; }
    public Guid StudentId { get; private set; }
    public Guid OfferingId { get; private set; }
    public EnrolmentStatus Status { get; private set; }
    public Guid EnrolledBy { get; private set; }
    public DateTimeOffset EnrolledAt { get; private set; }

    private Enrolment()
    {
    }

    public static Enrolment Enrol(Guid studentId, Guid offeringId, Guid enrolledBy, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            StudentId = Guard.NotEmpty(studentId, "enrolment.student_invalid"),
            OfferingId = Guard.NotEmpty(offeringId, "enrolment.offering_invalid"),
            EnrolledBy = Guard.NotEmpty(enrolledBy, "enrolment.enrolled_by_invalid"),
            Status = EnrolmentStatus.Active,
            EnrolledAt = now
        };

    /// <summary>
    /// Allowed moves: Active to Withdrawn, Active to Completed, Withdrawn to Active (re-enrol the same row).
    /// Completed is final. Anything else (including "no change") throws <c>enrolment.invalid_transition</c>.
    /// </summary>
    public void ChangeStatus(EnrolmentStatus newStatus)
    {
        var allowed = (Status, newStatus) switch
        {
            (EnrolmentStatus.Active, EnrolmentStatus.Withdrawn) => true,
            (EnrolmentStatus.Active, EnrolmentStatus.Completed) => true,
            (EnrolmentStatus.Withdrawn, EnrolmentStatus.Active) => true,
            _ => false
        };

        if (!allowed)
        {
            throw new DomainException("enrolment.invalid_transition");
        }

        Status = newStatus;
    }
}
