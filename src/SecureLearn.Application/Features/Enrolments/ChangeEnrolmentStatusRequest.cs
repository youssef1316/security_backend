namespace SecureLearn.Application.Features.Enrolments;

/// <summary>
/// Body of <c>PATCH /api/students-admin/enrolments/{enrolmentId}</c>: the wanted status, exactly <c>active</c>,
/// <c>withdrawn</c> or <c>completed</c> (lower case, as stored). Which move is allowed from the current status is the domain's call (D11).
/// </summary>
public sealed record ChangeEnrolmentStatusRequest(string? Status);
