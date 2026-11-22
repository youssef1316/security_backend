namespace SecureLearn.Application.Features.Security;

/// <summary>The thresholds and caps of the System Admin reports (S11). One place, so the code and the docs agree.</summary>
public static class SecurityReportRules
{
    /// <summary>The widest time window one report request may cover (guide section 13.5).</summary>
    public static readonly TimeSpan MaxWindow = TimeSpan.FromDays(90);

    /// <summary>The window used when <c>from</c> is not sent: the last 7 days before <c>to</c>.</summary>
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromDays(7);

    /// <summary>A burst is flagged when MORE than this many failed logins happen from one IP (or for one email) ...</summary>
    public const int BurstThreshold = 10;

    /// <summary>... within this sliding window (guide: "10 per IP per 15 minutes").</summary>
    public static readonly TimeSpan BurstWindow = TimeSpan.FromMinutes(15);

    /// <summary>One user with sessions from at least this many different IP addresses inside the report window is "unusual".</summary>
    public const int UnusualSessionIpCount = 3;

    /// <summary>At most this many burst / unusual-IP incidents are looked at per request (the newest ones). A tighter window shows older ones.</summary>
    public const int MaxAggregateIncidents = 1000;

    /// <summary>Incidents come from several tables and are merged in memory, so <c>page * pageSize</c> may not pass this.</summary>
    public const int MaxIncidentDepth = 10_000;

    /// <summary>Per user, the JSON access report lists at most this many sessions, login attempts and actions (the totals are exact).</summary>
    public const int MaxAccessItemsPerSection = 25;

    /// <summary>The CSV export refuses (400) to produce more rows than this, so one request can never build an unbounded file.</summary>
    public const int MaxCsvRows = 50_000;

    /// <summary>Audit actions that are plain sign-in traffic or refusals, not "privileged actions performed" (guide section 13.6).</summary>
    public static readonly IReadOnlyList<string> NotPrivilegedActions =
    [
        Domain.Constants.AuditActions.LoginSucceeded,
        Domain.Constants.AuditActions.LoginFailed,
        Domain.Constants.AuditActions.Logout,
        Domain.Constants.AuditActions.AccessDenied,
    ];
}
