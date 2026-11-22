using SecureLearn.Domain.Common;

namespace SecureLearn.Domain.Entities;

/// <summary>A notice to one offering, or to everyone when <see cref="OfferingId"/> is null.</summary>
public sealed class Announcement : ISoftDeletable
{
    public const int TitleMaxLength = 200;
    public const int BodyMaxLength = 10000;

    public Guid Id { get; private set; }
    public Guid? OfferingId { get; private set; }
    public Guid AuthorId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Body { get; private set; } = string.Empty;
    public DateTimeOffset PublishedAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }

    private Announcement()
    {
    }

    public static Announcement Publish(Guid? offeringId, Guid authorId, string title, string body, DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            OfferingId = offeringId is null ? null : Guard.NotEmpty(offeringId.Value, "announcement.offering_invalid"),
            AuthorId = Guard.NotEmpty(authorId, "announcement.author_invalid"),
            Title = Guard.Required(title, TitleMaxLength, "announcement.title_invalid"),
            Body = Guard.Required(body, BodyMaxLength, "announcement.body_invalid"),
            PublishedAt = now,
            CreatedAt = now
        };

    public void MarkDeleted(DateTimeOffset now) => DeletedAt ??= now;
}
