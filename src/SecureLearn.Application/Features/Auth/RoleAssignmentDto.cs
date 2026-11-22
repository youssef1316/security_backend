namespace SecureLearn.Application.Features.Auth;

/// <summary>A role the user holds right now. <c>ScopeId</c> is the offering id for course roles, null for global ones.</summary>
public sealed record RoleAssignmentDto(string Role, string ScopeType, Guid? ScopeId);
