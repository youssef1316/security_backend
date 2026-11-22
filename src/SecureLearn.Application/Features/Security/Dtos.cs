using System.Text.Json.Nodes;

namespace SecureLearn.Application.Features.Security;

/// <summary>
/// One security incident. <see cref="Email"/> is the account's email when the user is known, otherwise the email that was typed
/// at the login form (then <see cref="UserId"/> is null). <see cref="Count"/> is set for the burst and unusual-IP kinds.
/// <see cref="Detail"/> is a short server-made text (route and status, upload reason, ...), never a request value.
/// </summary>
public sealed record IncidentDto(
    DateTimeOffset OccurredAt,
    string Type,
    Guid? UserId,
    string? Email,
    string? IpAddress,
    string? CorrelationId,
    int? Count,
    string? Detail);

/// <summary>One row of <c>login_attempts</c>. <see cref="UserId"/> is filled when the email belongs to an account.</summary>
public sealed record LoginAttemptDto(
    long Id,
    DateTimeOffset AttemptedAt,
    string NormalizedEmail,
    Guid? UserId,
    string? IpAddress,
    bool Succeeded,
    string? FailureReason);

/// <summary>
/// One row of <c>audit_logs</c> for the System Admin. <see cref="OldValues"/> / <see cref="NewValues"/> are cleaned: always null for
/// <c>grade.*</c> rows, and every property that looks like a secret or a grade value (mark, feedback, grade, score) is removed.
/// </summary>
public sealed record AuditLogEntryDto(
    long Id,
    DateTimeOffset OccurredAt,
    Guid? UserId,
    string? UserEmail,
    string Action,
    string? EntityType,
    string? EntityId,
    string? IpAddress,
    string? CorrelationId,
    JsonNode? OldValues,
    JsonNode? NewValues);

/// <summary>One page of the access report. Users are ordered by email.</summary>
public sealed record AccessReportDto(
    DateTimeOffset From,
    DateTimeOffset To,
    DateTimeOffset GeneratedAt,
    int MaxItemsPerSection,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<AccessReportUserDto> Items);

public sealed record AccessReportUserDto(
    Guid UserId,
    string Email,
    string FullName,
    bool IsActive,
    IReadOnlyList<AccessRoleDto> Roles,
    AccessSectionDto<AccessSessionDto> Sessions,
    AccessLoginsDto LoginAttempts,
    AccessSectionDto<AccessActionDto> PrivilegedActions,
    int AccessDeniedCount);

/// <summary>A role assignment that overlaps the report window. <see cref="IsCurrent"/> = valid right now.</summary>
public sealed record AccessRoleDto(
    string Role,
    string Scope,
    Guid? OfferingId,
    string? CourseCode,
    string? AcademicYear,
    string? Term,
    DateTimeOffset ValidFrom,
    DateTimeOffset? ValidUntil,
    bool IsCurrent,
    Guid? AssignedBy,
    string? AssignedByEmail);

/// <summary>The exact <see cref="Total"/> inside the window and the newest <see cref="Items"/> (at most 25).</summary>
public sealed record AccessSectionDto<T>(int Total, IReadOnlyList<T> Items);

public sealed record AccessLoginsDto(int Succeeded, int Failed, IReadOnlyList<AccessLoginAttemptDto> Items);

public sealed record AccessSessionDto(DateTimeOffset CreatedAt, DateTimeOffset LastSeenAt, string? IpAddress, DateTimeOffset? RevokedAt);

public sealed record AccessLoginAttemptDto(DateTimeOffset AttemptedAt, string? IpAddress, bool Succeeded, string? FailureReason);

/// <summary>An audit row the user wrote. Only what happened and to which record: never the old / new values.</summary>
public sealed record AccessActionDto(
    DateTimeOffset OccurredAt, string Action, string? EntityType, string? EntityId, string? IpAddress, string? CorrelationId);

/// <summary>One CSV line: a user and ONE of their role assignments (or no role at all), plus the user's activity counts in the window.</summary>
public sealed record AccessCsvRow(
    Guid UserId,
    string Email,
    string FullName,
    bool IsActive,
    string? Role,
    string? Scope,
    string? CourseCode,
    string? AcademicYear,
    string? Term,
    Guid? OfferingId,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidUntil,
    bool? IsCurrent,
    string? AssignedByEmail,
    int Sessions,
    int LoginsSucceeded,
    int LoginsFailed,
    DateTimeOffset? LastLoginAt,
    int PrivilegedActions,
    int AccessDenied);

/// <summary>The finished CSV text and its download name.</summary>
public sealed record AccessCsvFile(string FileName, string Content);
