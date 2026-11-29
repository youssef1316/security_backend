using SecureLearn.Domain.Common;

namespace SecureLearn.Domain.Entities;

/// <summary>An uploaded teaching file. The file itself lives in storage under <see cref="StorageKey"/> (server-generated, never a path from the client).</summary>
public sealed class CourseMaterial : IHasTimestamps, ISoftDeletable
{
    public const int TitleMaxLength = 200;
    public const int StorageKeyMaxLength = 300;
    public const int ContentTypeMaxLength = 100;

    public Guid Id { get; private set; }
    public Guid OfferingId { get; private set; }
    public Guid UploadedBy { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string StorageKey { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public long SizeBytes { get; private set; }
    public string Sha256 { get; private set; } = string.Empty;

    /// <summary>Students cannot see the file before this moment. Null means visible at once.</summary>
    public DateTimeOffset? VisibleFrom { get; private set; }

    /// <summary>Staff can hide a material from students at any time (hidden = same 404 as a missing one). Staff always see it.</summary>
    public bool IsHidden { get; private set; }

    /// <summary>The weekly segment (1 to <see cref="Semester.WeekCount"/>) the file belongs to; null = "General" (no week).</summary>
    public int? WeekNumber { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    private CourseMaterial()
    {
    }

    public static CourseMaterial Upload(Guid offeringId, Guid uploadedBy, string title, string storageKey,
        string contentType, long sizeBytes, string sha256, DateTimeOffset? visibleFrom,
        int? weekNumber = null, bool isHidden = false) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            OfferingId = Guard.NotEmpty(offeringId, "material.offering_invalid"),
            UploadedBy = Guard.NotEmpty(uploadedBy, "material.uploaded_by_invalid"),
            Title = Guard.Required(title, TitleMaxLength, "material.title_invalid"),
            StorageKey = Guard.Required(storageKey, StorageKeyMaxLength, "material.storage_key_invalid"),
            ContentType = Guard.Required(contentType, ContentTypeMaxLength, "material.content_type_invalid"),
            SizeBytes = sizeBytes > 0 ? sizeBytes : throw new Exceptions.DomainException("material.size_invalid"),
            Sha256 = Guard.Sha256Hex(sha256, "material.sha256_invalid"),
            VisibleFrom = visibleFrom,
            WeekNumber = EnsureWeek(weekNumber),
            IsHidden = isHidden
        };

    public void Update(string title, DateTimeOffset? visibleFrom)
    {
        Title = Guard.Required(title, TitleMaxLength, "material.title_invalid");
        VisibleFrom = visibleFrom;
    }

    public void Hide() => IsHidden = true;

    public void Show() => IsHidden = false;

    /// <summary>What a student may see: not deleted, not hidden, and the <see cref="VisibleFrom"/> time has passed.</summary>
    public bool IsVisibleAt(DateTimeOffset now) => DeletedAt is null && !IsHidden && (VisibleFrom is null || VisibleFrom <= now);

    public void MarkDeleted(DateTimeOffset now) => DeletedAt ??= now;

    private static int? EnsureWeek(int? weekNumber) =>
        weekNumber is { } week && !Semester.IsValidWeek(week) ? throw new Exceptions.DomainException("material.week_invalid") : weekNumber;
}
