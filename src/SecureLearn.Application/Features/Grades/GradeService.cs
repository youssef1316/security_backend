using Microsoft.Extensions.Logging;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Completion;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Grades;

/// <summary>
/// Grades of one offering. The caller's right to the offering and the action is decided BEFORE these methods run, by the role
/// policy and <c>[RequireCourseAction]</c> on the route (404 not linked, 403 not allowed). Every method then checks from the
/// database that the submission (or assignment) belongs to the route's offering (IDOR).
/// <para><b>State machine.</b> No grade -> <c>PUT</c> (TA, Lecturer) creates a DRAFT -> <c>PUT</c> again edits the draft ->
/// <c>POST .../assignments/{a}/grades/publish</c> (Lecturer only, "publish all", the only way to publish) makes every draft of the
/// assignment PUBLISHED, visible to the students -> from then on only the Course Director changes it (<c>PATCH</c> with <c>If-Match</c>). A published grade is never touched by <c>PUT</c> (409), and cannot go
/// back to draft. Every write adds its audit row to the same save.</para>
/// </summary>
public sealed class GradeService(
    IGradeGateway gateway,
    IAssignmentGateway assignments,
    IAnnouncementGateway announcements,
    CompletionService completion,
    IAuditLogger audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    ILogger<GradeService> logger)
{
    /// <summary>TA / Lecturer: create or update the DRAFT grade of a submission. A published grade answers 409.</summary>
    public async Task<Result<GradeDto>> AssignAsync(Guid offeringId, Guid submissionId, AssignGradeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<GradeDto>.Fail(Errors.Unauthorized());
        }

        var context = await gateway.FindContextAsync(offeringId, submissionId, cancellationToken);
        if (context is null)
        {
            return Result<GradeDto>.Fail(SubmissionNotFound());
        }

        var now = clock.UtcNow;
        var grade = await gateway.FindForUpdateAsync(submissionId, cancellationToken);
        if (grade is null)
        {
            // The domain checks the range 0..max mark and the 2 decimals (DomainException -> 400).
            grade = Grade.Assign(submissionId, actorId, request.Mark!.Value, context.MaxMark, request.Feedback, now);
            gateway.Add(grade);
            audit.Add(new AuditEntry(AuditActions.GradeCreate, actorId, "grade", grade.Id.ToString(), Values(offeringId, context, grade)));

            // The unique index on submission_id is the backstop when two graders create the first draft at the same moment.
            if (!await unitOfWork.TrySaveChangesAsync(cancellationToken))
            {
                return Result<GradeDto>.Fail(Errors.Conflict("grade.conflict", "The grade was changed by someone else. Reload and try again."));
            }

            return Result<GradeDto>.Ok(ToDto(grade));
        }

        if (grade.IsPublished)
        {
            // Only the Course Director edits a published grade (PATCH). Locked for TA and Lecturer alike.
            return Result<GradeDto>.Fail(Errors.Conflict("grade.published_locked", "A published grade can only be changed by the Course Director."));
        }

        var before = Values(offeringId, context, grade);
        grade.Edit(actorId, request.Mark!.Value, context.MaxMark, request.Feedback, now);
        audit.Add(new AuditEntry(AuditActions.GradeUpdate, actorId, "grade", grade.Id.ToString(), Values(offeringId, context, grade), before));

        // A concurrent save (another grader, or a publish) makes this throw DbUpdateConcurrencyException: the handler answers 409.
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<GradeDto>.Ok(ToDto(grade));
    }

    /// <summary>
    /// Lecturer only: publish every DRAFT grade of the assignment ("publish all", the only way to publish). All or nothing: one
    /// save, one transaction, one audit row per grade. Refused with 409 <c>grade.ungraded_submissions</c> while any student's latest
    /// submission has no grade (students who never submitted count as 0 and do not block). Grades that are already published are
    /// left alone. When drafts were published, a course-wide announcement "Grades published: ..." (NO marks in it) is added in the
    /// SAME save. Afterwards the automatic completion check runs for the offering (a failure there is logged, never fails the publish:
    /// the daily job retries). If any draft was changed by someone else meanwhile, the whole publish is refused with 409.
    /// </summary>
    public async Task<Result<BulkPublishResultDto>> PublishAllAsync(Guid offeringId, Guid assignmentId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } actorId)
        {
            return Result<BulkPublishResultDto>.Fail(Errors.Unauthorized());
        }

        var assignment = await assignments.FindForUpdateAsync(offeringId, assignmentId, cancellationToken);
        if (assignment is null)
        {
            return Result<BulkPublishResultDto>.Fail(Errors.NotFound("assignment.not_found", "The assignment was not found."));
        }

        var ungraded = await gateway.CountUngradedLatestSubmissionsAsync(assignmentId, cancellationToken);
        if (ungraded > 0)
        {
            return Result<BulkPublishResultDto>.Fail(Errors.Conflict(
                "grade.ungraded_submissions", "Every submission needs a grade before the grades can be published."));
        }

        var drafts = await gateway.ListDraftsForUpdateAsync(assignmentId, cancellationToken);
        var now = clock.UtcNow;
        foreach (var grade in drafts)
        {
            grade.Publish(actorId, now);
            audit.Add(new AuditEntry(
                AuditActions.GradePublish, actorId, "grade", grade.Id.ToString(),
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["offeringId"] = offeringId,
                    ["assignmentId"] = assignmentId,
                    ["submissionId"] = grade.SubmissionId,
                    ["status"] = "published",
                    ["bulk"] = true,
                },
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["status"] = "draft" }));
        }

        if (drafts.Count > 0)
        {
            // The same notice goes to the whole course, so it must carry no mark, name or feedback (nothing leaks between students).
            var title = $"Grades published: {assignment.Title}";
            var announcement = Announcement.Publish(
                offeringId, actorId, title.Length > Announcement.TitleMaxLength ? title[..Announcement.TitleMaxLength] : title,
                $"Grades for {assignment.Title} have been published.", now);
            announcements.Add(announcement);
            audit.Add(new AuditEntry(
                AuditActions.AnnouncementCreate, actorId, "announcement", announcement.Id.ToString(),
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["offeringId"] = offeringId, ["title"] = announcement.Title }));

            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        await TryCompleteAsync(offeringId, cancellationToken);
        return Result<BulkPublishResultDto>.Ok(new BulkPublishResultDto(assignmentId, drafts.Count, [.. drafts.Select(g => g.SubmissionId)]));
    }

    // The publish is already saved; completion is a consequence of it, not a part of it. If it fails (database hiccup), the
    // daily CompletionBackgroundService runs the same check again, so the publish must not turn into an error for the Lecturer.
    private async Task TryCompleteAsync(Guid offeringId, CancellationToken cancellationToken)
    {
        try
        {
            var completed = await completion.EvaluateOfferingAsync(offeringId, cancellationToken);
            if (completed > 0)
            {
                logger.LogInformation("Completed {Count} enrolment(s) of offering {OfferingId} after a grade publish.", completed, offeringId);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The completion check of offering {OfferingId} failed after a grade publish; the daily job will retry.", offeringId);
        }
    }

    /// <summary>
    /// Course Director only: change a PUBLISHED grade. <paramref name="ifMatch"/> is the raw <c>If-Match</c> header: missing = 428,
    /// not a version = 400, not the current version = 409. A draft is not the director's to change (409).
    /// The audit row holds the old AND the new mark and feedback.
    /// </summary>
    public async Task<Result<GradeDto>> EditAsync(Guid offeringId, Guid submissionId, string? ifMatch, EditGradeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<GradeDto>.Fail(Errors.Unauthorized());
        }

        if (string.IsNullOrWhiteSpace(ifMatch))
        {
            return Result<GradeDto>.Fail(Errors.PreconditionRequired(
                "grade.if_match_required", "Send the grade's ETag in the If-Match header."));
        }

        if (!GradeVersion.TryParse(ifMatch, out var expected))
        {
            return Result<GradeDto>.Fail(Errors.Validation(
                "grade.if_match_invalid", "The If-Match header must be the ETag of the grade.",
                new Dictionary<string, string[]>(StringComparer.Ordinal) { ["ifMatch"] = ["The If-Match header must be the ETag of the grade."] }));
        }

        var context = await gateway.FindContextAsync(offeringId, submissionId, cancellationToken);
        if (context is null)
        {
            return Result<GradeDto>.Fail(SubmissionNotFound());
        }

        var grade = await gateway.FindForUpdateAsync(submissionId, cancellationToken);
        if (grade is null)
        {
            return Result<GradeDto>.Fail(GradeNotFound());
        }

        if (!grade.IsPublished)
        {
            return Result<GradeDto>.Fail(Errors.Conflict("grade.not_published", "Only a published grade is edited by the Course Director."));
        }

        if (grade.Version != expected)
        {
            return Result<GradeDto>.Fail(Errors.Conflict("grade.version_conflict", "The grade was changed by someone else. Reload it and try again."));
        }

        var before = Values(offeringId, context, grade);
        grade.Edit(actorId, request.Mark ?? grade.Mark, context.MaxMark, request.Feedback is null ? grade.Feedback : request.Feedback, clock.UtcNow);
        audit.Add(new AuditEntry(AuditActions.GradeUpdate, actorId, "grade", grade.Id.ToString(), Values(offeringId, context, grade), before));

        // The row version loaded above is the concurrency token of the UPDATE: a save between our read and this one -> 409.
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<GradeDto>.Ok(ToDto(grade));
    }

    /// <summary>A student's own PUBLISHED grades. The student comes from the session, never from the request.</summary>
    public async Task<Result<PagedResult<StudentGradeDto>>> ListMineAsync(PageQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (currentUser.UserId is not { } userId)
        {
            return Result<PagedResult<StudentGradeDto>>.Fail(Errors.Unauthorized());
        }

        return Result<PagedResult<StudentGradeDto>>.Ok(await gateway.ListPublishedForStudentAsync(
            userId, PagedResult<StudentGradeDto>.ClampPage(query.Page), PagedResult<StudentGradeDto>.ClampPageSize(query.PageSize), cancellationToken));
    }

    // The audited fields. The logger keeps only what changed between the old and the new map.
    private static Dictionary<string, object?> Values(Guid offeringId, GradeContext context, Grade grade) => new(StringComparer.Ordinal)
    {
        ["offeringId"] = offeringId,
        ["assignmentId"] = context.AssignmentId,
        ["submissionId"] = grade.SubmissionId,
        ["mark"] = grade.Mark,
        ["feedback"] = grade.Feedback,
        ["status"] = grade.IsPublished ? "published" : "draft",
    };

    private static GradeDto ToDto(Grade g) =>
        new(g.Id, g.SubmissionId, g.Mark, g.Feedback, g.IsPublished ? "published" : "draft", g.GradedBy, g.UpdatedAt, g.ReleasedAt, GradeVersion.ToETag(g.Version));

    private static Error SubmissionNotFound() => Errors.NotFound("submission.not_found", "The submission was not found.");

    private static Error GradeNotFound() => Errors.NotFound("grade.not_found", "The submission has no grade yet.");
}
