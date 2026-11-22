using Microsoft.Extensions.Logging;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Uploads;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Submissions;

/// <summary>
/// Student submissions and the staff views of them. The caller's right to the offering is decided BEFORE these methods run,
/// by the role policy and <c>[RequireCourseAction]</c> on the route (404 not linked, 403 not allowed: a COMPLETED student who
/// may only read, D43, gets 403 on submit). The upload itself goes through the shared <see cref="UploadIntake"/> (D72, D74).
/// <para><b>Own data only:</b> the student's id always comes from the session. Another student's submission is a plain 404.</para>
/// </summary>
public sealed class SubmissionService(
    ISubmissionGateway gateway,
    UploadIntake uploads,
    IFileStorage storage,
    IAuditLogger audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    ILogger<SubmissionService> logger)
{
    /// <summary>
    /// Stores one file as the next attempt of the signed-in student. <c>is_late</c> is decided here, from the server clock and the
    /// assignment's due date (never from the client). The attempt number is "highest so far + 1", read under a per-(assignment,
    /// student) lock inside the transaction; the unique index on (assignment, student, attempt) is the backstop.
    /// </summary>
    public async Task<Result<StudentSubmissionDto>> SubmitAsync(Guid offeringId, Guid assignmentId, UploadedFile? file, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } studentId)
        {
            return Result<StudentSubmissionDto>.Fail(Errors.Unauthorized());
        }

        // An assignment of another offering (or a deleted one) is not found: checked BEFORE any byte is staged.
        var target = await gateway.FindTargetAsync(offeringId, assignmentId, cancellationToken);
        if (target is null)
        {
            return Result<StudentSubmissionDto>.Fail(AssignmentNotFound());
        }

        var received = await uploads.ReceiveAsync("submission", offeringId, file, cancellationToken);
        if (!received.IsSuccess)
        {
            return Result<StudentSubmissionDto>.Fail(received.Error!);
        }

        var upload = received.Value!;
        var storageKey = StorageKeys.ForOffering(offeringId);

        // File first, row second: an orphan file is harmless, a row without a file is not. If the save fails the file goes again.
        await uploads.CommitAsync(upload, storageKey, cancellationToken);
        Submission submission;
        try
        {
            await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);
            await gateway.LockAttemptsAsync(assignmentId, studentId, cancellationToken);
            var attemptNo = await gateway.NextAttemptNoAsync(assignmentId, studentId, cancellationToken);

            submission = Submission.Create(
                assignmentId, studentId, attemptNo, storageKey, upload.Name.DisplayName, upload.Type.ContentType,
                upload.Staged.SizeBytes, upload.Staged.Sha256, clock.UtcNow, target.DueAt); // IsLate = now > due date, decided in the domain
            gateway.Add(submission);
            audit.Add(new AuditEntry(
                AuditActions.SubmissionCreate, studentId, "submission", submission.Id.ToString(),
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["offeringId"] = offeringId,
                    ["assignmentId"] = assignmentId,
                    ["attemptNo"] = submission.AttemptNo,
                    ["isLate"] = submission.IsLate,
                    ["contentType"] = submission.ContentType,
                    ["sizeBytes"] = submission.SizeBytes,
                    ["sha256"] = submission.Sha256,
                }));
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await uploads.DeleteStoredAsync(storageKey);
            throw;
        }

        return Result<StudentSubmissionDto>.Ok(new StudentSubmissionDto(
            submission.Id, offeringId, assignmentId, target.Title, submission.AttemptNo, submission.OriginalFilename,
            submission.ContentType, submission.SizeBytes, submission.Sha256, submission.SubmittedAt, submission.IsLate));
    }

    public async Task<Result<PagedResult<StudentSubmissionDto>>> ListMineAsync(PageQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (currentUser.UserId is not { } studentId)
        {
            return Result<PagedResult<StudentSubmissionDto>>.Fail(Errors.Unauthorized());
        }

        return Result<PagedResult<StudentSubmissionDto>>.Ok(await gateway.ListForStudentAsync(
            studentId, PagedResult<StudentSubmissionDto>.ClampPage(query.Page), PagedResult<StudentSubmissionDto>.ClampPageSize(query.PageSize), cancellationToken));
    }

    public async Task<Result<SubmissionDownload>> DownloadMineAsync(Guid submissionId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } studentId)
        {
            return Result<SubmissionDownload>.Fail(Errors.Unauthorized());
        }

        return await OpenAsync(await gateway.FindStudentFileAsync(studentId, submissionId, cancellationToken), submissionId, cancellationToken);
    }

    /// <summary>TA / Lecturer / Course Director: the submissions of one assignment. 404 when the assignment is not in this offering.</summary>
    public async Task<Result<PagedResult<StaffSubmissionDto>>> ListForAssignmentAsync(Guid offeringId, Guid assignmentId, PageQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (await gateway.FindTargetAsync(offeringId, assignmentId, cancellationToken) is null)
        {
            return Result<PagedResult<StaffSubmissionDto>>.Fail(AssignmentNotFound());
        }

        return Result<PagedResult<StaffSubmissionDto>>.Ok(await gateway.ListForStaffAsync(
            offeringId, assignmentId, PagedResult<StaffSubmissionDto>.ClampPage(query.Page), PagedResult<StaffSubmissionDto>.ClampPageSize(query.PageSize), cancellationToken));
    }

    /// <summary>TA / Lecturer / Course Director: the file of a submission of this offering. Another offering's submission is 404.</summary>
    public async Task<Result<SubmissionDownload>> DownloadAsync(Guid offeringId, Guid submissionId, CancellationToken cancellationToken) =>
        await OpenAsync(await gateway.FindStaffFileAsync(offeringId, submissionId, cancellationToken), submissionId, cancellationToken);

    private async Task<Result<SubmissionDownload>> OpenAsync(SubmissionFile? file, Guid submissionId, CancellationToken cancellationToken)
    {
        if (file is null)
        {
            return Result<SubmissionDownload>.Fail(SubmissionNotFound());
        }

        var stream = await storage.OpenReadAsync(file.StorageKey, cancellationToken);
        if (stream is null)
        {
            // The row exists but the file is gone: a server problem. The client only sees a plain 404.
            logger.LogError("submission file missing in storage for submission {SubmissionId}", submissionId);
            return Result<SubmissionDownload>.Fail(SubmissionNotFound());
        }

        return Result<SubmissionDownload>.Ok(new SubmissionDownload(
            stream, file.ContentType, DownloadFileName.Build(file.OriginalFilename, file.ContentType, "submission"), file.SizeBytes));
    }

    private static Error AssignmentNotFound() => Errors.NotFound("assignment.not_found", "The assignment was not found.");

    private static Error SubmissionNotFound() => Errors.NotFound("submission.not_found", "The submission was not found.");
}
