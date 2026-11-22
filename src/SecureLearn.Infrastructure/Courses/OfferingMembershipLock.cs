using Microsoft.EntityFrameworkCore;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Courses;

/// <summary>
/// The one per-offering lock behind the no-self-grading rule (D44, D59). "Assign staff" (S7) and "enrol / re-activate a
/// student" (S8) both take it, through THIS method, so they cannot disagree on the key: the second of two concurrent requests
/// waits until the first commits, then its check sees the first one's row.
/// </summary>
internal static class OfferingMembershipLock
{
    /// <summary>Transaction-scoped advisory lock keyed by the offering id. Needs an open transaction; released at commit or rollback.</summary>
    public static async Task AcquireAsync(AppDbContext db, Guid offeringId, CancellationToken cancellationToken) =>
        // Interpolated = parameterised, never string concatenation.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({offeringId.ToString()}, 0))", cancellationToken);
}
