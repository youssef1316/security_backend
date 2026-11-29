namespace SecureLearn.Application.Features.Completion;

/// <summary>
/// The course total of one student, in percent: the sum over the graded assignments of <c>mark / max mark x weight</c>.
/// Pure arithmetic (no database), so the rule is easy to test. Ungraded assignments are never passed in.
/// </summary>
public static class CourseResultCalculator
{
    /// <summary>The total rounded to 2 decimals (what a student would see), compared with the passing grade by the caller.</summary>
    public static decimal Total(IEnumerable<GradedAssignmentScore> scores)
    {
        ArgumentNullException.ThrowIfNull(scores);
        var total = 0m;
        foreach (var score in scores)
        {
            if (score.MaxMark <= 0)
            {
                continue; // the domain forbids it; never divide by zero
            }

            total += (score.PublishedMark ?? 0m) / score.MaxMark * score.WeightPercent;
        }

        return decimal.Round(total, 2, MidpointRounding.AwayFromZero);
    }
}
