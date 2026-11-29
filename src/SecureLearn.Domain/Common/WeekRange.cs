namespace SecureLearn.Domain.Common;

/// <summary>One weekly segment of an offering: <see cref="Number"/> counts from 1, both dates are inclusive (a 7-day block).</summary>
public sealed record WeekRange(int Number, DateOnly StartDate, DateOnly EndDate);
