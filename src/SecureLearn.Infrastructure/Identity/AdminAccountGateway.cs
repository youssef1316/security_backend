using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Admin;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Identity;

/// <summary>
/// Identity + <c>user_roles</c> behind <see cref="IAdminAccountGateway"/>. Reads are <c>AsNoTracking</c> projections;
/// writes change tracked entities and leave the saving to the service's single SaveChanges (see the port's remarks).
/// </summary>
internal sealed class AdminAccountGateway(UserManager<User> users, IPasswordHasher<User> hasher, AppDbContext db, IClock clock) : IAdminAccountGateway
{
    // Any constant works: every "who is the last System Admin" decision takes this same transaction-scoped lock.
    private const long SystemAdminLockKey = 7_301_000_001;

    public Task<PagedResult<AdminUserDto>> ListAsync(string? search, int page, int pageSize, CancellationToken cancellationToken) =>
        ListCoreAsync(db.Users.AsNoTracking(), search, page, pageSize, cancellationToken); // the soft-delete filter hides deleted accounts

    public Task<PagedResult<AdminUserDto>> ListStudentAccountsAsync(string? search, int page, int pageSize, CancellationToken cancellationToken) =>
        ListCoreAsync(db.Users.AsNoTracking().Where(IsStudentAccount(clock.UtcNow)), search, page, pageSize, cancellationToken);

    public Task<bool> IsStudentAccountAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().Where(u => u.Id == userId).Where(IsStudentAccount(clock.UtcNow)).AnyAsync(cancellationToken);

    private async Task<PagedResult<AdminUserDto>> ListCoreAsync(
        IQueryable<User> query, string? search, int page, int pageSize, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(search))
        {
            // User text only ever travels as a parameter. % _ and \ are escaped so "100%" is matched literally.
            var pattern = $"%{LikePattern.Escape(search)}%";
            query = query.Where(u =>
                EF.Functions.ILike(u.Email!, pattern, "\\")
                || EF.Functions.ILike(u.FullName, pattern, "\\")
                || (u.UniversityId != null && EF.Functions.ILike(u.UniversityId, pattern, "\\")));
        }

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderByDescending(u => u.CreatedAt).ThenBy(u => u.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(Projection)
            .ToListAsync(cancellationToken);

        var roles = await RoleQueries.GetValidForUsersAsync(db, rows.Select(r => r.Id).ToList(), clock.UtcNow, cancellationToken);
        return new PagedResult<AdminUserDto>(rows.Select(r => ToDto(r, roles)).ToList(), page, pageSize, total);
    }

    /// <summary>
    /// The one definition of a "student account" (D101): holds the global Student role now AND no other role row that is
    /// still open (<c>valid_until</c> null or in the future), whatever its scope. Everything else (staff, admins, people
    /// with no role) is not a student account.
    /// </summary>
    private System.Linq.Expressions.Expression<Func<User, bool>> IsStudentAccount(DateTimeOffset now) =>
        u => db.UserRoles.Any(ur => ur.UserId == u.Id
                 && ur.ScopeType == ScopeType.Global
                 && ur.ValidFrom <= now && (ur.ValidUntil == null || ur.ValidUntil > now)
                 && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == RoleNames.Student))
             && !db.UserRoles.Any(ur => ur.UserId == u.Id
                 && (ur.ValidUntil == null || ur.ValidUntil > now)
                 && !(ur.ScopeType == ScopeType.Global && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == RoleNames.Student)));

    public async Task<AdminUserDto?> GetAsync(Guid userId, CancellationToken cancellationToken)
    {
        var row = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(Projection).FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var roles = await RoleQueries.GetValidForUsersAsync(db, [userId], clock.UtcNow, cancellationToken);
        return ToDto(row, roles);
    }

    public Task<AdminAccountState?> FindAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new AdminAccountState(u.Id, u.Email ?? string.Empty, u.FullName, u.UniversityId, u.DepartmentId, u.IsActive))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<Result<CreatedAccount>> CreateAsync(
        NewAccount account, Guid assignedBy, DateTimeOffset temporaryPasswordExpiresAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);

        // The unique indexes also cover soft-deleted accounts (D14), so look at deleted rows too.
        var normalizedEmail = users.NormalizeEmail(account.Email);
        if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.NormalizedEmail == normalizedEmail, cancellationToken))
        {
            return Result<CreatedAccount>.Fail(Errors.Conflict("user.email_taken", "An account with this email already exists."));
        }

        if (account.UniversityId is not null
            && await db.Users.IgnoreQueryFilters().AnyAsync(u => u.UniversityId == account.UniversityId, cancellationToken))
        {
            return Result<CreatedAccount>.Fail(Errors.Conflict("user.university_id_taken", "An account with this university id already exists."));
        }

        if (account.DepartmentId is { } departmentId && !await db.Departments.AnyAsync(d => d.Id == departmentId, cancellationToken))
        {
            return Result<CreatedAccount>.Fail(DepartmentNotFound());
        }

        Role? marker = null;
        if (account.MarkerRole is not null)
        {
            marker = await db.Roles.FirstOrDefaultAsync(r => r.Name == account.MarkerRole, cancellationToken);
            if (marker is null)
            {
                return Result<CreatedAccount>.Fail(Errors.NotFound("role.not_found", "The role was not found."));
            }
        }

        var user = User.Create(account.Email, account.FullName, account.UniversityId, account.DepartmentId);
        user.RequireInitialPasswordChange(temporaryPasswordExpiresAt);

        // Random temporary password (D61). UserManager hashes it (PBKDF2) and saves the user row now; the raw value is
        // returned to the caller once and is never stored, logged or audited.
        var temporaryPassword = await TemporaryPasswordGenerator.GenerateValidAsync(users, user);
        IdentityResult created;
        try
        {
            created = await users.CreateAsync(user, temporaryPassword);
        }
        catch (DbUpdateException)
        {
            // Two requests with the same email at the same moment: the unique index decided.
            return Result<CreatedAccount>.Fail(Errors.Conflict("user.conflict", "An account with these details already exists."));
        }

        if (!created.Succeeded)
        {
            var duplicate = created.Errors.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName));
            return duplicate
                ? Result<CreatedAccount>.Fail(Errors.Conflict("user.email_taken", "An account with this email already exists."))
                : Result<CreatedAccount>.Fail(Errors.Validation(
                    "user.invalid", "The account details are not valid.",
                    new Dictionary<string, string[]>(StringComparer.Ordinal) { ["email"] = ["'Email' is not valid."] }));
        }

        if (marker is not null)
        {
            db.UserRoles.Add(UserRole.Global(user.Id, marker.Id, assignedBy, clock.UtcNow));
        }

        return Result<CreatedAccount>.Ok(new CreatedAccount(user.Id, temporaryPassword));
    }

    public async Task<string> SetTemporaryPasswordAsync(Guid userId, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstAsync(u => u.Id == userId, cancellationToken);
        var password = await TemporaryPasswordGenerator.GenerateValidAsync(users, user);

        // Changes tracked state only (the service saves once, with the audit row and the session revocation).
        user.PasswordHash = hasher.HashPassword(user, password);
        user.SecurityStamp = Guid.NewGuid().ToString(); // every cookie still around fails its next security check
        user.RequireInitialPasswordChange(expiresAt);
        user.LockoutEnd = null;                          // a locked-out user must be able to use the new password
        user.AccessFailedCount = 0;
        return password;
    }

    public async Task<Result> UpdateProfileAsync(
        Guid userId, string fullName, string? universityId, Guid? departmentId, CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return Result.Fail(Errors.NotFound("user.not_found", "The user was not found."));
        }

        if (universityId is not null && !string.Equals(universityId, user.UniversityId, StringComparison.Ordinal)
            && await db.Users.IgnoreQueryFilters().AnyAsync(u => u.UniversityId == universityId && u.Id != userId, cancellationToken))
        {
            return Result.Fail(Errors.Conflict("user.university_id_taken", "An account with this university id already exists."));
        }

        if (departmentId is { } id && id != user.DepartmentId && !await db.Departments.AnyAsync(d => d.Id == id, cancellationToken))
        {
            return Result.Fail(DepartmentNotFound());
        }

        user.UpdateProfile(fullName, universityId, departmentId);
        return Result.Ok();
    }

    public async Task SetDepartmentAsync(Guid userId, Guid departmentId, CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstAsync(u => u.Id == userId, cancellationToken);
        user.ChangeDepartment(departmentId); // tracked only; the service saves once with the audit rows
    }

    public async Task SetActiveAsync(Guid userId, bool isActive, CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstAsync(u => u.Id == userId, cancellationToken);
        if (isActive)
        {
            user.Reactivate();
            return;
        }

        user.Deactivate();
        // A new stamp makes every cookie that is still around fail its next security check (belt and braces: the
        // service also revokes the session rows at once).
        user.SecurityStamp = Guid.NewGuid().ToString();
    }

    public async Task LockSystemAdminChangesAsync(CancellationToken cancellationToken) =>
        // Interpolated = parameterised (EF turns the value into a parameter). Released when the transaction ends.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({SystemAdminLockKey})", cancellationToken);

    public async Task<int> CountActiveSystemAdminsAsync(Guid? excludingUserId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        return await (
                from userRole in db.UserRoles.AsNoTracking()
                join role in db.Roles.AsNoTracking() on userRole.RoleId equals role.Id
                join user in db.Users.AsNoTracking() on userRole.UserId equals user.Id // soft-deleted users drop out here
                where role.Name == RoleNames.SystemAdmin
                      && userRole.ScopeType == ScopeType.Global
                      && userRole.ValidFrom <= now
                      && (userRole.ValidUntil == null || userRole.ValidUntil > now)
                      && user.IsActive
                      && (excludingUserId == null || user.Id != excludingUserId)
                select user.Id)
            .Distinct()
            .CountAsync(cancellationToken);
    }

    public async Task<bool> HoldsGlobalRoleAsync(Guid userId, string role, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        return await (
                from userRole in db.UserRoles.AsNoTracking()
                join r in db.Roles.AsNoTracking() on userRole.RoleId equals r.Id
                where userRole.UserId == userId
                      && r.Name == role
                      && userRole.ScopeType == ScopeType.Global
                      && userRole.ValidFrom <= now
                      && (userRole.ValidUntil == null || userRole.ValidUntil > now)
                select userRole.UserId)
            .AnyAsync(cancellationToken);
    }

    public async Task<RoleAssignOutcome> AssignGlobalRoleAsync(Guid userId, string role, Guid assignedBy, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var roleId = await db.Roles.Where(r => r.Name == role).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(cancellationToken);
        if (roleId is null)
        {
            return RoleAssignOutcome.RoleMissing;
        }

        // The key is (user, role, scope): a revoked role keeps its row, so it is reinstated instead of duplicated.
        var existing = await db.UserRoles.FirstOrDefaultAsync(
            ur => ur.UserId == userId && ur.RoleId == roleId && ur.ScopeId == UserRole.GlobalScopeId, cancellationToken);
        if (existing is null)
        {
            db.UserRoles.Add(UserRole.Global(userId, roleId.Value, assignedBy, now));
        }
        else if (existing.IsValidAt(now))
        {
            return RoleAssignOutcome.AlreadyHeld;
        }
        else
        {
            existing.Reinstate(assignedBy, now);
        }

        // A role given must take effect without waiting for the next login (D106). Sessions are NOT revoked on a grant.
        var user = await db.Users.FirstAsync(u => u.Id == userId, cancellationToken);
        user.SecurityStamp = Guid.NewGuid().ToString();
        return RoleAssignOutcome.Assigned;
    }

    public async Task<bool> RevokeGlobalRoleAsync(Guid userId, string role, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var roleId = await db.Roles.Where(r => r.Name == role).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(cancellationToken);
        if (roleId is null)
        {
            return false;
        }

        var row = await db.UserRoles.FirstOrDefaultAsync(
            ur => ur.UserId == userId && ur.RoleId == roleId && ur.ScopeId == UserRole.GlobalScopeId, cancellationToken);
        if (row is null || !row.IsValidAt(now))
        {
            return false;
        }

        row.Revoke(now); // valid_until = now; the row stays for history
        var user = await db.Users.FirstAsync(u => u.Id == userId, cancellationToken);
        user.SecurityStamp = Guid.NewGuid().ToString(); // the user's cookies re-check their roles / are refused
        return true;
    }

    public Task<Guid[]> RevokeCourseDirectorScopeRolesAsync(Guid userId, CancellationToken cancellationToken) =>
        RevokeCourseScopeRolesAsync(userId, RoleNames.CourseDirector, cancellationToken);

    public async Task<Guid[]> RevokeCourseScopeRolesAsync(Guid userId, string role, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var roleId = await db.Roles.Where(r => r.Name == role)
            .Select(r => (Guid?)r.Id).FirstOrDefaultAsync(cancellationToken);
        if (roleId is null)
        {
            return [];
        }

        var rows = await db.UserRoles
            .Where(ur => ur.UserId == userId && ur.RoleId == roleId && ur.ScopeType == ScopeType.Course
                         && ur.ValidFrom <= now && (ur.ValidUntil == null || ur.ValidUntil > now))
            .ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            row.Revoke(now); // valid_until = now; the row stays for history
        }

        return rows.Select(r => r.ScopeId).ToArray();
    }

    public async Task<bool> DirectsActiveOfferingAsync(Guid userId, DateOnly today, CancellationToken cancellationToken) =>
        await (
                // The join on courses applies the course soft-delete filter: an offering of a deleted course does not count.
                from offering in db.CourseOfferings.AsNoTracking()
                join course in db.Courses.AsNoTracking() on offering.CourseId equals course.Id
                where offering.CourseDirectorId == userId && offering.EndDate >= today
                select offering.Id)
            .AnyAsync(cancellationToken);

    public async Task<IReadOnlyList<EndedRole>> RevokeAllRolesAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;

        // Every row that has not ended yet, including one that starts in the future (it must not come alive later).
        var rows = await (
                from userRole in db.UserRoles
                join role in db.Roles on userRole.RoleId equals role.Id
                where userRole.UserId == userId && (userRole.ValidUntil == null || userRole.ValidUntil > now)
                select new { Row = userRole, role.Name })
            .ToListAsync(cancellationToken);

        var ended = new List<EndedRole>(rows.Count);
        foreach (var item in rows)
        {
            item.Row.Revoke(now); // valid_until = now; the row stays for history
            ended.Add(item.Row.ScopeType == ScopeType.Global
                ? new EndedRole(item.Name!, "global", null)
                : new EndedRole(item.Name!, "course", item.Row.ScopeId));
        }

        return ended;
    }

    public async Task MarkDeletedAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.FirstAsync(u => u.Id == userId, cancellationToken);
        user.MarkDeleted(clock.UtcNow); // deleted_at = now and inactive; email and university id are left as they are
        user.SecurityStamp = Guid.NewGuid().ToString(); // every cookie still around fails its next security check
    }

    private static System.Linq.Expressions.Expression<Func<User, UserRow>> Projection =>
        u => new UserRow(
            u.Id, u.Email ?? string.Empty, u.FullName, u.UniversityId, u.DepartmentId, u.IsActive,
            u.MustChangePassword, u.LockoutEnd, u.CreatedAt);

    private AdminUserDto ToDto(UserRow row, Dictionary<Guid, List<RoleAssignmentDto>> roles) =>
        new(row.Id, row.Email, row.FullName, row.UniversityId, row.DepartmentId, row.IsActive, row.MustChangePassword,
            row.LockoutEnd is { } end && end > clock.UtcNow, row.CreatedAt,
            roles.TryGetValue(row.Id, out var list) ? list : []);

    private static Error DepartmentNotFound() => Errors.Validation(
        "department.not_found", "The department was not found.",
        new Dictionary<string, string[]>(StringComparer.Ordinal) { ["departmentId"] = ["The department does not exist."] });

    // Never selects the password hash or security stamp.
    private sealed record UserRow(
        Guid Id, string Email, string FullName, string? UniversityId, Guid? DepartmentId, bool IsActive,
        bool MustChangePassword, DateTimeOffset? LockoutEnd, DateTimeOffset CreatedAt);
}
