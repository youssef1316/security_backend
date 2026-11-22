namespace SecureLearn.Application.Features.Staff;

/// <summary>
/// Body of <c>POST /api/offerings/{offeringId}/staff</c>. <c>Role</c> must be exactly <c>TA</c> or <c>Lecturer</c>.
/// <c>ValidUntil</c> (optional, must be in the future) ends the assignment automatically; without it the role stays until revoked.
/// </summary>
public sealed record AssignStaffRequest(Guid? UserId, string? Role, DateTimeOffset? ValidUntil);
