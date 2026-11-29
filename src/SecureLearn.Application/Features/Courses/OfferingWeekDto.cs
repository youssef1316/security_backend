using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Courses;

/// <summary>One weekly segment of an offering: <c>number</c> 1..weekCount, both dates inclusive (a 7-day block from the offering's start date).</summary>
public sealed record OfferingWeekDto(int Number, DateOnly StartDate, DateOnly EndDate)
{
    /// <summary>The weeks of an offering, calculated from its start date (not stored).</summary>
    public static IReadOnlyList<OfferingWeekDto> For(DateOnly startDate, int weekCount) =>
        [.. CourseOffering.WeeksFor(startDate, weekCount).Select(w => new OfferingWeekDto(w.Number, w.StartDate, w.EndDate))];
}
