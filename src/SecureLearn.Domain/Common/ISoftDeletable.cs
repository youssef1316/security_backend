namespace SecureLearn.Domain.Common;

/// <summary>
/// Entities that are never physically removed: "deleting" sets <see cref="DeletedAt"/>.
/// Only users, departments, programmes, courses, course materials, assignments and announcements.
/// </summary>
public interface ISoftDeletable
{
    DateTimeOffset? DeletedAt { get; }

    /// <summary>Marks the entity as deleted. Calling it twice keeps the first timestamp.</summary>
    void MarkDeleted(DateTimeOffset now);
}
