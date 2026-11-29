namespace SecureLearn.Application.Features.Courses;

/// <summary>The one rule for a passing grade: 0 to 100 with at most 2 decimals (the column is numeric(5,2)).</summary>
internal static class PassingGradeRules
{
    public const string Message = "'Passing Grade' must be between 0 and 100 with at most 2 decimals.";

    public static bool IsValid(decimal value) => value is >= 0 and <= 100 && decimal.Round(value, 2) == value;
}
