using SecureLearn.Domain.Enums;

namespace SecureLearn.Application.Features.Enrolments;

/// <summary>The API spelling of <see cref="EnrolmentStatus"/>: lower-case text, the same as the database column.</summary>
public static class EnrolmentStatuses
{
    public static string ToText(EnrolmentStatus status) => status switch
    {
        EnrolmentStatus.Active => "active",
        EnrolmentStatus.Withdrawn => "withdrawn",
        EnrolmentStatus.Completed => "completed",
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    public static bool TryParse(string? text, out EnrolmentStatus status)
    {
        switch (text)
        {
            case "active":
                status = EnrolmentStatus.Active;
                return true;
            case "withdrawn":
                status = EnrolmentStatus.Withdrawn;
                return true;
            case "completed":
                status = EnrolmentStatus.Completed;
                return true;
            default:
                status = default;
                return false;
        }
    }
}
