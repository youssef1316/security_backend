using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Features.Admin;

/// <summary>What <see cref="DirectorHandover.RunAsync"/> did: the offering ids taken over and the audit rows to write for them.</summary>
public sealed record DirectorHandoverResult(IReadOnlyList<Guid> OfferingIds, IReadOnlyList<AuditEntry> OfferingAudits)
{
    /// <summary>The ids as sorted text, the shape the audit values use.</summary>
    public string[] SortedOfferingIds() => [.. OfferingIds.Select(id => id.ToString()).Order(StringComparer.Ordinal)];
}

/// <summary>
/// The ONE place that makes someone Course Director of a department (D103): the user joins the department and takes over
/// the department's active offerings. Used by the role route (<see cref="AdminRoleService.AssignAsync"/>) and by account
/// creation with <c>role = CourseDirector</c> (<see cref="AdminUserService.CreateAsync"/>), so the two can never differ.
/// <para>It changes tracked state only and adds the <c>user.update</c> row itself; the caller adds its own role / user audit
/// row, then <see cref="DirectorHandoverResult.OfferingAudits"/>, and saves ONCE inside its own transaction.</para>
/// </summary>
public sealed class DirectorHandover(
    IAdminAccountGateway accounts,
    IOfferingHandoverGateway handover,
    IAuditLogger audit,
    IClock clock)
{
    /// <summary>400 on the <c>departmentId</c> field: a Course Director always belongs to a department.</summary>
    public static Error DepartmentRequired() => DepartmentError(
        "department.required", "A department is required for the CourseDirector role.", "'Department Id' is required for the CourseDirector role.");

    /// <summary>400 on the <c>departmentId</c> field (the contract the front end relies on); a validation error like in the user routes.</summary>
    public static Error DepartmentNotFound() => DepartmentError(
        "department.not_found", "The department was not found.", "The department does not exist.");

    /// <summary>Null when the department exists and is not soft-deleted, else <see cref="DepartmentNotFound"/>.</summary>
    public async Task<Error?> CheckDepartmentAsync(Guid departmentId, CancellationToken cancellationToken) =>
        await handover.DepartmentExistsAsync(departmentId, cancellationToken) ? null : DepartmentNotFound();

    /// <summary>
    /// Moves the user into <paramref name="departmentId"/> (skipped when <paramref name="currentDepartmentId"/> already is it)
    /// and hands over every active offering of the department. "Active" = the course is not deleted, belongs to the
    /// department and its end date is today or later. Needs an open transaction. Nothing is saved here.
    /// </summary>
    public async Task<Result<DirectorHandoverResult>> RunAsync(
        Guid userId, Guid departmentId, Guid? currentDepartmentId, Guid actorId, CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        var offerings = await handover.ListActiveOfferingsAsync(departmentId, today, cancellationToken);
        var offeringIds = offerings.Select(o => o.OfferingId).ToArray();

        if (offeringIds.Length > 0)
        {
            // Same lock as staff assignment and enrolment (D59), then D44/D70: nobody may direct an offering they are
            // a student of. One such offering refuses the whole assignment; nothing was saved yet, so nothing changes.
            await handover.LockOfferingsAsync(offeringIds, cancellationToken);
            if (await handover.HasLiveEnrolmentOnAnyAsync(userId, offeringIds, cancellationToken))
            {
                return Result<DirectorHandoverResult>.Fail(Errors.Conflict(
                    "course_director.enrolled_student",
                    "This person is enrolled as a student on an offering of this department and cannot also direct it."));
            }
        }

        if (currentDepartmentId != departmentId)
        {
            await accounts.SetDepartmentAsync(userId, departmentId, cancellationToken);
            audit.Add(new AuditEntry(
                AuditActions.UserUpdate, actorId, "user", userId.ToString(),
                new Dictionary<string, object?> { ["departmentId"] = departmentId },
                new Dictionary<string, object?> { ["departmentId"] = currentDepartmentId }));
        }

        var offeringAudits = new List<AuditEntry>();
        foreach (var offering in offerings)
        {
            if (!await handover.HandOverAsync(offering.OfferingId, userId, actorId, cancellationToken))
            {
                return Result<DirectorHandoverResult>.Fail(Errors.NotFound("role.not_found", "The role was not found."));
            }

            offeringAudits.Add(new AuditEntry(
                AuditActions.OfferingDirectorChange, actorId, "offering", offering.OfferingId.ToString(),
                new Dictionary<string, object?> { ["courseDirectorId"] = userId, ["handoverDepartmentId"] = departmentId },
                new Dictionary<string, object?> { ["courseDirectorId"] = offering.CurrentDirectorId }));
        }

        return Result<DirectorHandoverResult>.Ok(new DirectorHandoverResult(offeringIds, offeringAudits));
    }

    private static Error DepartmentError(string code, string message, string fieldMessage) => Errors.Validation(
        code, message,
        new Dictionary<string, string[]>(StringComparer.Ordinal) { ["departmentId"] = [fieldMessage] });
}
