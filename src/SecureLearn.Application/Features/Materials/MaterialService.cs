using FluentValidation;
using Microsoft.Extensions.Logging;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Uploads;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Materials;

/// <summary>
/// Course materials of one offering: list, upload, download, soft delete. The caller's right to the offering is decided
/// BEFORE these methods run, by <c>[RequireCourseAction]</c> on the route (404 not linked, 403 not allowed).
/// <para><b>Who sees what:</b> a caller who may upload (TA, Lecturer) is "staff" and sees every material; everyone else who
/// may view (students, also completed ones) sees only materials that are not hidden and whose <c>visible_from</c> has passed.
/// A hidden or not-yet-visible material answers 404 on download, exactly like a missing one. A material id of another offering, or a soft-deleted one, is 404 too.</para>
/// </summary>
public sealed class MaterialService(
    IMaterialGateway gateway,
    ICourseAccessService access,
    UploadIntake uploads,
    IFileStorage storage,
    IValidator<UploadMaterialRequest> requestValidator,
    IAuditLogger audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    IClock clock,
    ILogger<MaterialService> logger)
{
    public async Task<Result<PagedResult<MaterialDto>>> ListAsync(Guid offeringId, PageQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (currentUser.UserId is not { } userId)
        {
            return Result<PagedResult<MaterialDto>>.Fail(Errors.Unauthorized());
        }

        var visibleAt = await VisibleAtAsync(userId, offeringId, cancellationToken);
        return Result<PagedResult<MaterialDto>>.Ok(await gateway.ListAsync(
            offeringId, visibleAt, PagedResult<MaterialDto>.ClampPage(query.Page), PagedResult<MaterialDto>.ClampPageSize(query.PageSize), cancellationToken));
    }

    public async Task<Result<MaterialDto>> UploadAsync(Guid offeringId, UploadMaterialRequest request, UploadedFile? file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<MaterialDto>.Fail(Errors.Unauthorized());
        }

        var validation = await requestValidator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            var fields = validation.Errors
                .GroupBy(e => char.ToLowerInvariant(e.PropertyName[0]) + e.PropertyName[1..], StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct(StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);
            return Result<MaterialDto>.Fail(Errors.Validation("material.invalid", "The upload fields are not valid.", fields));
        }

        var received = await uploads.ReceiveAsync("material", offeringId, file, cancellationToken);
        if (!received.IsSuccess)
        {
            return Result<MaterialDto>.Fail(received.Error!);
        }

        var upload = received.Value!;
        var title = string.IsNullOrWhiteSpace(request.Title)
            ? (upload.Name.BaseName.Length == 0 ? "Untitled material" : upload.Name.BaseName)
            : request.Title.Trim();
        if (title.Length > CourseMaterial.TitleMaxLength)
        {
            title = title[..CourseMaterial.TitleMaxLength];
        }

        var storageKey = StorageKeys.ForOffering(offeringId);
        CourseMaterial material;
        try
        {
            material = CourseMaterial.Upload(
                offeringId, actorId, title, storageKey, upload.Type.ContentType, upload.Staged.SizeBytes, upload.Staged.Sha256,
                request.VisibleFrom?.ToUniversalTime(), // Npgsql only accepts offset 0 for timestamptz
                request.Week, request.Hidden);
        }
        catch
        {
            await uploads.DiscardAsync(upload);
            throw;
        }

        // File first, row second: an orphan file is harmless, a row without a file is not. If the save fails the file goes again.
        await uploads.CommitAsync(upload, storageKey, cancellationToken);
        try
        {
            gateway.Add(material);
            audit.Add(new AuditEntry(
                AuditActions.MaterialUpload, actorId, "material", material.Id.ToString(),
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["offeringId"] = offeringId,
                    ["title"] = material.Title,
                    ["contentType"] = material.ContentType,
                    ["sizeBytes"] = material.SizeBytes,
                    ["sha256"] = material.Sha256,
                    ["visibleFrom"] = material.VisibleFrom,
                    ["weekNumber"] = material.WeekNumber,
                    ["isHidden"] = material.IsHidden,
                }));
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await uploads.DeleteStoredAsync(storageKey);
            throw;
        }

        return Result<MaterialDto>.Ok(ToDto(material));
    }

    /// <summary>
    /// TA / Lecturer: hide a material from students or show it again (<c>UploadMaterial</c> on the route, so a Course Director gets 403).
    /// The file stays in the database and storage. Setting the state it already has is fine (no change, no audit row).
    /// </summary>
    public async Task<Result<MaterialDto>> SetVisibilityAsync(Guid offeringId, Guid materialId, SetMaterialVisibilityRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<MaterialDto>.Fail(Errors.Unauthorized());
        }

        var material = await gateway.FindForUpdateAsync(offeringId, materialId, cancellationToken);
        if (material is null)
        {
            return Result<MaterialDto>.Fail(NotFound());
        }

        var hidden = request.Hidden!.Value;
        if (material.IsHidden != hidden)
        {
            if (hidden)
            {
                material.Hide();
            }
            else
            {
                material.Show();
            }

            audit.Add(new AuditEntry(
                AuditActions.MaterialVisibilityChange, actorId, "material", material.Id.ToString(),
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["offeringId"] = offeringId, ["isHidden"] = material.IsHidden },
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["offeringId"] = offeringId, ["isHidden"] = !material.IsHidden }));
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return Result<MaterialDto>.Ok(ToDto(material));
    }

    public async Task<Result<MaterialDownload>> DownloadAsync(Guid offeringId, Guid materialId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Result<MaterialDownload>.Fail(Errors.Unauthorized());
        }

        var visibleAt = await VisibleAtAsync(userId, offeringId, cancellationToken);
        var file = await gateway.FindFileAsync(offeringId, materialId, visibleAt, cancellationToken);
        if (file is null)
        {
            return Result<MaterialDownload>.Fail(NotFound());
        }

        var stream = await storage.OpenReadAsync(file.StorageKey, cancellationToken);
        if (stream is null)
        {
            // The row exists but the file is gone: a server problem. The client only sees a plain 404.
            logger.LogError("material file missing in storage for material {MaterialId} in offering {OfferingId}", materialId, offeringId);
            return Result<MaterialDownload>.Fail(NotFound());
        }

        return Result<MaterialDownload>.Ok(new MaterialDownload(stream, file.ContentType, DownloadName(file), file.SizeBytes));
    }

    public async Task<Result> DeleteAsync(Guid offeringId, Guid materialId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } actorId)
        {
            return Result.Fail(Errors.Unauthorized());
        }

        var material = await gateway.FindForUpdateAsync(offeringId, materialId, cancellationToken);
        if (material is null)
        {
            return Result.Fail(NotFound());
        }

        material.MarkDeleted(clock.UtcNow); // soft delete: the row and the stored file stay (recoverable, auditable)
        audit.Add(new AuditEntry(
            AuditActions.MaterialDelete, actorId, "material", material.Id.ToString(), null,
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["offeringId"] = offeringId,
                ["title"] = material.Title,
                ["sha256"] = material.Sha256,
            }));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Ok();
    }

    // Staff see everything (null = no visibility filter); everyone else only what is visible now. "Staff" = may upload here.
    private async Task<DateTimeOffset?> VisibleAtAsync(Guid userId, Guid offeringId, CancellationToken cancellationToken) =>
        await access.CheckAsync(userId, offeringId, CourseAction.UploadMaterial, cancellationToken) == CourseAccessDecision.Allowed
            ? null
            : clock.UtcNow;

    // The database keeps no original filename (no column, no migration): the download name is the title with the extension
    // of the STORED type, so name and content always agree.
    internal static string DownloadName(MaterialFile file) => DownloadFileName.Build(file.Title, file.ContentType, "material");

    private static MaterialDto ToDto(CourseMaterial m) => new(
        m.Id, m.OfferingId, m.Title, m.ContentType, m.SizeBytes, m.Sha256, m.VisibleFrom, m.CreatedAt, m.WeekNumber, m.IsHidden);

    private static Error NotFound() => Errors.NotFound("material.not_found", "The material was not found.");
}
