using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Features.Staff;

/// <summary>
/// Course Director use cases on one offering's TA / Lecturer staff, plus the staff directory. The caller's right to the
/// offering (<see cref="CourseAction.AssignStaff"/>, 404 when not linked) is decided BEFORE these methods run, by the
/// <c>[RequireCourseAction]</c> attribute on the route.
/// </summary>
public sealed class StaffService(
    IStaffAssignmentGateway gateway,
    IAuditLogger audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock)
{
    public async Task<Result<IReadOnlyList<StaffMemberDto>>> ListAsync(Guid offeringId, CancellationToken cancellationToken) =>
        Result<IReadOnlyList<StaffMemberDto>>.Ok(await gateway.ListCurrentAsync(offeringId, cancellationToken));

    public async Task<Result<StaffMemberDto>> AssignAsync(Guid offeringId, AssignStaffRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<StaffMemberDto>.Fail(Errors.Unauthorized());
        }

        var role = request.Role?.Trim() ?? string.Empty;
        if (!StaffRoles.Assignable.Contains(role))
        {
            return Result<StaffMemberDto>.Fail(NotAssignable());
        }

        var now = clock.UtcNow;
        var validUntil = request.ValidUntil?.ToUniversalTime(); // Npgsql only accepts offset 0 for timestamptz
        if (validUntil is { } until && until <= now)
        {
            return Result<StaffMemberDto>.Fail(Errors.Validation(
                "staff.valid_until_past", "The end of the assignment must be in the future.",
                new Dictionary<string, string[]>(StringComparer.Ordinal) { ["validUntil"] = ["'Valid Until' must be in the future."] }));
        }

        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        // Serialise with the enrolment use case of the same offering (S8): the D44 check below must see its writes.
        await gateway.LockOfferingMembershipAsync(offeringId, cancellationToken);

        // One answer for "no such person", "deactivated", "does not hold the TA/Lecturer marker" and "is a Students Admin
        // or System Admin": a Course Director cannot use this route to find out which accounts exist or what they are.
        // The staff directory lists exactly the people who pass this test.
        var target = await gateway.FindTargetAsync(request.UserId!.Value, cancellationToken);
        if (target is null
            || !target.IsActive
            || !target.GlobalRoles.Contains(role)
            || target.GlobalRoles.Contains(RoleNames.StudentsAdmin)
            || target.GlobalRoles.Contains(RoleNames.SystemAdmin))
        {
            return Result<StaffMemberDto>.Fail(Errors.NotFound("staff.target_not_found", "No such person can be assigned as staff."));
        }

        // D44 (no self-grading): someone who grades an offering must not be a student of it.
        if (await gateway.HasLiveEnrolmentAsync(target.Id, offeringId, cancellationToken))
        {
            return Result<StaffMemberDto>.Fail(Errors.Conflict(
                "staff.self_grading", "This person is enrolled as a student on this offering and cannot also be staff on it."));
        }

        switch (await gateway.AssignAsync(target.Id, role, offeringId, actorId, validUntil, cancellationToken))
        {
            case StaffAssignOutcome.AlreadyAssigned:
                return Result<StaffMemberDto>.Fail(AlreadyAssigned());
            case StaffAssignOutcome.RoleMissing:
                return Result<StaffMemberDto>.Fail(Errors.NotFound("role.not_found", "The role was not found."));
        }

        audit.Add(new AuditEntry(
            AuditActions.StaffAssign, actorId, "offering", offeringId.ToString(),
            new Dictionary<string, object?> { ["userId"] = target.Id, ["role"] = role, ["validUntil"] = validUntil }));

        if (!await unitOfWork.TrySaveChangesAsync(cancellationToken))
        {
            return Result<StaffMemberDto>.Fail(AlreadyAssigned());
        }

        await transaction.CommitAsync(cancellationToken);
        return Result<StaffMemberDto>.Ok(new StaffMemberDto(target.Id, target.FullName, target.UniversityId, role, now, validUntil));
    }

    /// <summary>
    /// Ends the assignment now (<c>valid_until = now</c>, the row stays for history). The effect is immediate because the
    /// course check reads the database on every request. Sessions are NOT revoked (D55): the person may still be staff
    /// elsewhere, and a global role claim in their cookie is only a coarse hint that refreshes within a minute.
    /// </summary>
    public async Task<Result> RevokeAsync(Guid offeringId, Guid userId, string? roleName, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } actorId)
        {
            return Result.Fail(Errors.Unauthorized());
        }

        var role = roleName?.Trim() ?? string.Empty;
        if (!StaffRoles.Assignable.Contains(role))
        {
            return Result.Fail(NotAssignable());
        }

        if (!await gateway.RevokeAsync(userId, role, offeringId, cancellationToken))
        {
            return Result.Fail(Errors.NotFound("staff.not_found", "That person does not hold this role on the offering."));
        }

        audit.Add(new AuditEntry(
            AuditActions.StaffRevoke, actorId, "offering", offeringId.ToString(),
            new Dictionary<string, object?> { ["assignment"] = null, ["endedAt"] = clock.UtcNow },
            new Dictionary<string, object?> { ["assignment"] = $"{userId}/{role}" }));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok();
    }

    public async Task<Result<PagedResult<StaffDirectoryEntryDto>>> SearchDirectoryAsync(StaffDirectoryQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var search = string.IsNullOrWhiteSpace(query.Q) ? null : query.Q.Trim();
        var role = string.IsNullOrWhiteSpace(query.Role) ? null : query.Role.Trim();
        var page = await gateway.SearchDirectoryAsync(
            role, search, PagedResult<StaffDirectoryEntryDto>.ClampPage(query.Page),
            PagedResult<StaffDirectoryEntryDto>.ClampPageSize(query.PageSize), cancellationToken);
        return Result<PagedResult<StaffDirectoryEntryDto>>.Ok(page);
    }

    private static Error NotAssignable() => Errors.Validation(
        "role.not_assignable",
        "Only TA and Lecturer can be assigned or revoked here.",
        new Dictionary<string, string[]>(StringComparer.Ordinal) { ["role"] = ["'Role' must be one of: TA, Lecturer."] });

    private static Error AlreadyAssigned() =>
        Errors.Conflict("staff.already_assigned", "This person already holds this role on the offering.");
}
