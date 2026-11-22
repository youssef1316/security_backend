namespace SecureLearn.Application.Features.Courses;

/// <summary>Small text rules shared by the Course Director validators.</summary>
internal static class CourseText
{
    public static bool HasNoControlCharacters(string? value) => value is null || !value.Any(char.IsControl);
}
