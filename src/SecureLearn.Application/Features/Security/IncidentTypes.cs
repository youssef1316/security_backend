namespace SecureLearn.Application.Features.Security;

/// <summary>The kinds of security incident the System Admin can list (guide section 13.5).</summary>
public static class IncidentTypes
{
    /// <summary>More than 10 failed logins from one IP address within 15 minutes.</summary>
    public const string FailedLoginBurstIp = "failed_login_burst_ip";

    /// <summary>More than 10 failed logins for one email within 15 minutes (from any addresses).</summary>
    public const string FailedLoginBurstEmail = "failed_login_burst_email";

    /// <summary>A login refused because the account is locked out.</summary>
    public const string Lockout = "lockout";

    /// <summary>An <c>access.denied</c> audit row (a signed-in user refused by a policy).</summary>
    public const string AccessDenied = "access_denied";

    /// <summary>An <c>upload.rejected</c> audit row.</summary>
    public const string UploadRejected = "upload_rejected";

    /// <summary>One user with sessions from several different IP addresses inside the window.</summary>
    public const string UnusualSessionIps = "unusual_session_ips";

    public static readonly IReadOnlyList<string> All =
        [FailedLoginBurstIp, FailedLoginBurstEmail, Lockout, AccessDenied, UploadRejected, UnusualSessionIps];
}
