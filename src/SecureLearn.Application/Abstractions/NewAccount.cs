namespace SecureLearn.Application.Abstractions;

/// <summary>What the System Admin supplies for a new account. <see cref="MarkerRole"/> is the optional global Student/TA/Lecturer marker.</summary>
public sealed record NewAccount(string Email, string FullName, string? UniversityId, Guid? DepartmentId, string? MarkerRole);
