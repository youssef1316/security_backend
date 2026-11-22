using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Application.Features.Enrolments;

/// <summary>
/// Students Admin use cases: look up offerings and students, list / create enrolments, change an enrolment's status.
/// A Students Admin has NO course action (no content, submissions or grades): the only gate is the role policy on the
/// routes, and the offering in a route is only checked to exist.
/// <para>Every write runs in a transaction that first takes the per-offering membership lock (D59), the same one staff
/// assignment takes, so the no-self-grading rule (D44) holds whichever of "enrol" and "assign staff" comes second.</para>
/// </summary>
public sealed class EnrolmentService(
    IEnrolmentGateway gateway,
    IAuditLogger audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock)
{
    public async Task<Result<PagedResult<StudentsAdminOfferingDto>>> ListOfferingsAsync(ListEnrolmentOfferingsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        return Result<PagedResult<StudentsAdminOfferingDto>>.Ok(await gateway.ListOfferingsAsync(
            PagedResult<StudentsAdminOfferingDto>.ClampPage(query.Page),
            PagedResult<StudentsAdminOfferingDto>.ClampPageSize(query.PageSize), cancellationToken));
    }

    public async Task<Result<PagedResult<StudentLookupEntryDto>>> SearchStudentsAsync(StudentLookupQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var search = string.IsNullOrWhiteSpace(query.Q) ? null : query.Q.Trim();
        return Result<PagedResult<StudentLookupEntryDto>>.Ok(await gateway.SearchStudentsAsync(
            search, PagedResult<StudentLookupEntryDto>.ClampPage(query.Page),
            PagedResult<StudentLookupEntryDto>.ClampPageSize(query.PageSize), cancellationToken));
    }

    public async Task<Result<PagedResult<EnrolmentDto>>> ListEnrolmentsAsync(Guid offeringId, ListEnrolmentsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!await gateway.OfferingExistsAsync(offeringId, cancellationToken))
        {
            return Result<PagedResult<EnrolmentDto>>.Fail(OfferingNotFound());
        }

        EnrolmentStatus? status = EnrolmentStatuses.TryParse(query.Status, out var parsed) ? parsed : null;
        return Result<PagedResult<EnrolmentDto>>.Ok(await gateway.ListEnrolmentsAsync(
            offeringId, status, PagedResult<EnrolmentDto>.ClampPage(query.Page),
            PagedResult<EnrolmentDto>.ClampPageSize(query.PageSize), cancellationToken));
    }

    public async Task<Result<EnrolmentDto>> EnrolAsync(Guid offeringId, EnrolStudentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<EnrolmentDto>.Fail(Errors.Unauthorized());
        }

        if (!await gateway.OfferingExistsAsync(offeringId, cancellationToken))
        {
            return Result<EnrolmentDto>.Fail(OfferingNotFound());
        }

        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        // Serialise with "assign staff" on the same offering (S7): the D44 check below must see its committed writes.
        await gateway.LockOfferingMembershipAsync(offeringId, cancellationToken);

        // One answer for "no such person", "deactivated", "does not hold the Student role" and "is a Students Admin or
        // System Admin": the route cannot be used to find out which accounts exist or what they are. The student lookup
        // lists exactly the people who pass this test.
        var target = await gateway.FindTargetAsync(request.StudentId!.Value, cancellationToken);
        if (!IsEnrollable(target))
        {
            return Result<EnrolmentDto>.Fail(Errors.NotFound("student.target_not_found", "No such person can be enrolled."));
        }

        // D44 (no self-grading): someone who grades or directs an offering must not be a student of it.
        if (await gateway.HasStaffRoleAsync(target!.Id, offeringId, cancellationToken))
        {
            return Result<EnrolmentDto>.Fail(SelfGrading());
        }

        if (await gateway.EnrolmentExistsAsync(target.Id, offeringId, cancellationToken))
        {
            return Result<EnrolmentDto>.Fail(AlreadyEnrolled());
        }

        var enrolment = Enrolment.Enrol(target.Id, offeringId, actorId, clock.UtcNow);
        gateway.AddEnrolment(enrolment);

        audit.Add(new AuditEntry(
            AuditActions.StudentAssign, actorId, "enrolment", enrolment.Id.ToString(),
            new Dictionary<string, object?>
            {
                ["studentId"] = target.Id,
                ["offeringId"] = offeringId,
                ["status"] = EnrolmentStatuses.ToText(enrolment.Status),
            }));

        // The unique index (student, offering) is the final word if two requests race past the check above.
        if (!await unitOfWork.TrySaveChangesAsync(cancellationToken))
        {
            return Result<EnrolmentDto>.Fail(AlreadyEnrolled());
        }

        await transaction.CommitAsync(cancellationToken);
        return Result<EnrolmentDto>.Ok(new EnrolmentDto(
            enrolment.Id, offeringId, target.Id, target.FullName, target.UniversityId,
            EnrolmentStatuses.ToText(enrolment.Status), enrolment.EnrolledAt));
    }

    /// <summary>
    /// Moves an enrolment (D11): active to withdrawn or completed, withdrawn back to active; completed is final; "no change"
    /// is refused. A refused move is 409 (the request is fine, the enrolment is in the wrong state).
    /// </summary>
    public async Task<Result<EnrolmentDto>> ChangeStatusAsync(Guid enrolmentId, ChangeEnrolmentStatusRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<EnrolmentDto>.Fail(Errors.Unauthorized());
        }

        if (!EnrolmentStatuses.TryParse(request.Status, out var newStatus))
        {
            return Result<EnrolmentDto>.Fail(Errors.Validation(
                "enrolment.status_invalid", "The status is not valid.",
                new Dictionary<string, string[]>(StringComparer.Ordinal) { ["status"] = ["'Status' must be one of: active, withdrawn, completed."] }));
        }

        // The offering of an enrolment never changes, so reading it before the lock is safe; the row itself is read after.
        if (await gateway.FindEnrolmentOfferingAsync(enrolmentId, cancellationToken) is not { } offeringId)
        {
            return Result<EnrolmentDto>.Fail(EnrolmentNotFound());
        }

        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
        await gateway.LockOfferingMembershipAsync(offeringId, cancellationToken);

        var enrolment = await gateway.FindEnrolmentAsync(enrolmentId, cancellationToken);
        if (enrolment is null)
        {
            return Result<EnrolmentDto>.Fail(EnrolmentNotFound());
        }

        var oldStatus = enrolment.Status;
        if (newStatus == EnrolmentStatus.Active && oldStatus == EnrolmentStatus.Withdrawn)
        {
            // Re-activating is an enrolment again: the same rules as POST (D44, and the person must still be a student).
            if (await gateway.HasStaffRoleAsync(enrolment.StudentId, offeringId, cancellationToken))
            {
                return Result<EnrolmentDto>.Fail(SelfGrading());
            }

            if (!IsEnrollable(await gateway.FindTargetAsync(enrolment.StudentId, cancellationToken)))
            {
                return Result<EnrolmentDto>.Fail(Errors.Conflict(
                    "enrolment.student_not_eligible", "This person can no longer be enrolled (deactivated or no longer a student)."));
            }
        }

        try
        {
            enrolment.ChangeStatus(newStatus);
        }
        catch (DomainException ex) when (ex.Code == "enrolment.invalid_transition")
        {
            return Result<EnrolmentDto>.Fail(Errors.Conflict(
                "enrolment.invalid_transition",
                $"An enrolment cannot move from {EnrolmentStatuses.ToText(oldStatus)} to {EnrolmentStatuses.ToText(newStatus)}."));
        }

        audit.Add(new AuditEntry(
            AuditActions.EnrolmentUpdate, actorId, "enrolment", enrolment.Id.ToString(),
            new Dictionary<string, object?> { ["status"] = EnrolmentStatuses.ToText(newStatus), ["offeringId"] = offeringId, ["studentId"] = enrolment.StudentId },
            new Dictionary<string, object?> { ["status"] = EnrolmentStatuses.ToText(oldStatus), ["offeringId"] = offeringId, ["studentId"] = enrolment.StudentId }));
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var dto = await gateway.GetEnrolmentAsync(enrolmentId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return dto is null ? Result<EnrolmentDto>.Fail(EnrolmentNotFound()) : Result<EnrolmentDto>.Ok(dto);
    }

    // Active, not deleted, holds the Student role and is not a system role holder (those have no academic access at all).
    private static bool IsEnrollable(StudentTarget? target) =>
        target is { IsActive: true }
        && target.GlobalRoles.Contains(RoleNames.Student)
        && !target.GlobalRoles.Contains(RoleNames.StudentsAdmin)
        && !target.GlobalRoles.Contains(RoleNames.SystemAdmin);

    private static Error OfferingNotFound() => Errors.NotFound("offering.not_found", "The offering was not found.");

    private static Error EnrolmentNotFound() => Errors.NotFound("enrolment.not_found", "The enrolment was not found.");

    private static Error SelfGrading() => Errors.Conflict(
        "enrolment.self_grading", "This person is staff on this offering and cannot also be a student of it.");

    private static Error AlreadyEnrolled() => Errors.Conflict(
        "enrolment.exists", "This student already has an enrolment on this offering. A withdrawn enrolment is re-activated with PATCH.");
}
