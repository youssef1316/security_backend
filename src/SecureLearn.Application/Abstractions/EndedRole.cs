namespace SecureLearn.Application.Abstractions;

/// <summary>One role row that account deletion ended: the role name, <c>global</c> or <c>course</c>, and the offering id for a course-scope row.</summary>
public sealed record EndedRole(string Role, string ScopeType, Guid? OfferingId);
