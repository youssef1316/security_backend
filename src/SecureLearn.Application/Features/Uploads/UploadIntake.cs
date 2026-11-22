using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Domain.Constants;

namespace SecureLearn.Application.Features.Uploads;

/// <summary>
/// The shared upload gate (course materials now, student submissions in S10): exactly one non-empty file, extension on the
/// allow-list, no hidden second extension, size counted WHILE streaming, magic bytes (and UTF-8 for .txt) checked on the
/// staged bytes, nothing after the file in the request. Every refusal writes an <c>upload.rejected</c> audit row (reason,
/// size, detected type; never content, never the client filename) and a Serilog warning.
/// <para>The file is staged first, so a refused file never reaches its final key. A passed file is returned as an
/// <see cref="AcceptedUpload"/>; the caller commits it after its own checks.</para>
/// </summary>
public sealed class UploadIntake(
    IFileStorage storage,
    IAuditLogger audit,
    IOptions<UploadOptions> options,
    ICurrentUser currentUser,
    ILogger<UploadIntake> logger)
{
    public async Task<Result<AcceptedUpload>> ReceiveAsync(string purpose, Guid offeringId, UploadedFile? file, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(purpose);
        var maxBytes = options.Value.MaxBytes;

        if (file is null)
        {
            return await RejectAsync(purpose, offeringId, "missing_file", 0, null, null,
                Invalid("upload.file_required", "Send exactly one file."), cancellationToken);
        }

        var name = FileNameSanitizer.Sanitize(file.FileName);
        var type = AllowedFileTypes.ForExtension(name.Extension);
        if (type is null)
        {
            return await RejectAsync(purpose, offeringId, "extension_not_allowed", 0, null, name.Extension,
                Invalid("upload.extension_not_allowed", $"Allowed file types: {string.Join(", ", AllowedFileTypes.Extensions)}."), cancellationToken);
        }

        if (name.DangerousInnerExtension)
        {
            return await RejectAsync(purpose, offeringId, "double_extension", 0, null, name.Extension,
                Invalid("upload.double_extension", "The file name hides a second extension."), cancellationToken);
        }

        // Count while streaming: the declared length of the request is never trusted.
        var staged = await storage.StageAsync(file.Content, maxBytes, cancellationToken);
        if (staged.File is not { } stagedFile)
        {
            return await RejectAsync(purpose, offeringId, "too_large", staged.BytesRead, null, name.Extension,
                Errors.PayloadTooLarge("upload.too_large", $"The file is larger than {maxBytes / (1024 * 1024)} MB."), cancellationToken);
        }

        var accepted = false;
        try
        {
            if (stagedFile.SizeBytes == 0)
            {
                return await RejectAsync(purpose, offeringId, "empty", 0, null, name.Extension,
                    Invalid("upload.empty", "The file is empty."), cancellationToken);
            }

            var detected = FileSignatureValidator.Detect(stagedFile.Header.Span);
            if (!FileSignatureValidator.Matches(type, stagedFile.Header.Span))
            {
                return await RejectAsync(purpose, offeringId, "signature_mismatch", stagedFile.SizeBytes, detected, name.Extension,
                    Invalid("upload.signature_mismatch", "The content of the file does not match its type."), cancellationToken);
            }

            if (type.Signature == FileSignatureKind.Utf8Text)
            {
                await using var staging = await storage.OpenStagedAsync(stagedFile, cancellationToken);
                if (!await FileSignatureValidator.IsValidUtf8TextAsync(staging, cancellationToken))
                {
                    return await RejectAsync(purpose, offeringId, "text_invalid", stagedFile.SizeBytes, detected, name.Extension,
                        Invalid("upload.text_invalid", "A .txt file must be valid UTF-8 text without NUL bytes."), cancellationToken);
                }
            }

            // The file part has been read to its end: anything after it (a second file, a text field) is refused.
            if (await file.HasMorePartsAsync(cancellationToken))
            {
                return await RejectAsync(purpose, offeringId, "parts_after_file", stagedFile.SizeBytes, detected, name.Extension,
                    Invalid("upload.single_file_only", "Send text fields first and exactly one file last, with nothing after it."), cancellationToken);
            }

            accepted = true;
            return Result<AcceptedUpload>.Ok(new AcceptedUpload(stagedFile, name, type));
        }
        finally
        {
            if (!accepted)
            {
                await storage.DiscardAsync(stagedFile);
            }
        }
    }

    /// <summary>Moves an accepted file to its final key (atomic rename).</summary>
    public Task CommitAsync(AcceptedUpload upload, string storageKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);
        return storage.CommitAsync(upload.Staged, storageKey, cancellationToken);
    }

    /// <summary>Drops an accepted but unused file (the caller's own check failed).</summary>
    public Task DiscardAsync(AcceptedUpload upload)
    {
        ArgumentNullException.ThrowIfNull(upload);
        return storage.DiscardAsync(upload.Staged);
    }

    /// <summary>Removes a committed file again (the database save failed).</summary>
    public Task DeleteStoredAsync(string storageKey) => storage.DeleteAsync(storageKey);

    private async Task<Result<AcceptedUpload>> RejectAsync(
        string purpose, Guid offeringId, string reason, long sizeBytes, string? detectedType, string? extension,
        Error error, CancellationToken cancellationToken)
    {
        logger.LogWarning(
            "upload.rejected purpose={Purpose} reason={Reason} sizeBytes={SizeBytes} detectedType={DetectedType} offering={OfferingId}",
            purpose, reason, sizeBytes, detectedType, offeringId);

        await audit.WriteNowAsync(new AuditEntry(
            AuditActions.UploadRejected, currentUser.UserId, "offering", offeringId.ToString(),
            new Dictionary<string, object?>
            {
                ["purpose"] = purpose,
                ["reason"] = reason,
                ["sizeBytes"] = sizeBytes,
                ["detectedType"] = detectedType,
                ["extension"] = extension is { Length: <= 10 } ? extension : null,
            }), cancellationToken);

        return Result<AcceptedUpload>.Fail(error);
    }

    private static Error Invalid(string code, string message) =>
        Errors.Validation(code, message, new Dictionary<string, string[]>(StringComparer.Ordinal) { ["file"] = [message] });
}
