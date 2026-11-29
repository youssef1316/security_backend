using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Identity;

/// <summary>Identity-backed implementation of <see cref="IAccountGateway"/>.</summary>
internal sealed class AccountGateway(
    UserManager<User> users,
    IPasswordHasher<User> hasher,
    AppDbContext db,
    IClock clock) : IAccountGateway
{
    // Built once with the same hasher settings as real passwords, so a "dummy" check costs the same time.
    private static (User User, string Hash)? _dummy;
    private static readonly Lock DummyLock = new();

    public async Task<AccountInfo?> FindByEmailAsync(string email, CancellationToken cancellationToken) =>
        ToInfo(await users.FindByEmailAsync(email));

    public async Task<AccountInfo?> FindByIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        var info = ToInfo(await users.FindByIdAsync(userId.ToString()));
        if (info is null)
        {
            return null;
        }

        // The profile department for GET /api/me (the soft-delete filter hides a deleted department: id stays, name is null).
        var userDepartment = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.DepartmentId).FirstOrDefaultAsync(cancellationToken);
        if (userDepartment is not { } departmentId)
        {
            return info;
        }

        var name = await db.Departments.AsNoTracking().Where(d => d.Id == departmentId).Select(d => d.Name).FirstOrDefaultAsync(cancellationToken);
        return info with { DepartmentId = name is null ? null : departmentId, DepartmentName = name };
    }

    public async Task<PasswordCheck> CheckPasswordAsync(Guid userId, string password, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            SimulatePasswordCheck(password);
            return PasswordCheck.Failed;
        }

        // A locked account is refused without counting. We still spend the time of a hash check so the answer
        // is not faster than a normal wrong password.
        if (await users.IsLockedOutAsync(user))
        {
            SimulatePasswordCheck(password);
            return PasswordCheck.LockedOut;
        }

        // Account without any password (only possible for rows made outside the app): nothing to verify.
        if (user.PasswordHash is null)
        {
            SimulatePasswordCheck(password);
            return PasswordCheck.Failed;
        }

        if (await users.CheckPasswordAsync(user, password))
        {
            // Right password, but a temporary one past its window (D61): refused like any failure. It is not a guess,
            // so it neither counts towards lockout nor resets the counter.
            if (user.IsTemporaryPasswordExpiredAt(clock.UtcNow))
            {
                return PasswordCheck.TemporaryPasswordExpired;
            }

            await users.ResetAccessFailedCountAsync(user);
            return PasswordCheck.Succeeded;
        }

        // Counts the failure; at the 5th the account is locked for 15 minutes (Identity options).
        await users.AccessFailedAsync(user);
        return await users.IsLockedOutAsync(user) ? PasswordCheck.LockedOut : PasswordCheck.Failed;
    }

    public void SimulatePasswordCheck(string password)
    {
        var (user, hash) = GetDummy();
        _ = hasher.VerifyHashedPassword(user, hash, password);
    }

    public Task<IReadOnlyList<RoleAssignmentDto>> GetRoleAssignmentsAsync(Guid userId, CancellationToken cancellationToken) =>
        GetRolesAsync(userId, cancellationToken);

    public async Task<Result> ChangePasswordAsync(
        Guid userId, string currentPassword, string newPassword, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Result.Fail(Errors.Unauthorized());
        }

        // One transaction: the new hash + stamp and the cleared "must change" flag are stored together (or not at all),
        // so a user can never be left with a new password and a flag that still locks them out.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Verifies the current password, runs every password rule, stores the new hash and updates the security stamp.
        var result = await users.ChangePasswordAsync(user, currentPassword, newPassword);
        if (result.Succeeded)
        {
            if (user.MustChangePassword)
            {
                user.ClearTemporaryPassword(); // the claim in the session is re-issued by the caller (D62)
                var cleared = await users.UpdateAsync(user);
                if (!cleared.Succeeded)
                {
                    throw new InvalidOperationException("Could not clear the temporary-password flag.");
                }
            }

            await transaction.CommitAsync(cancellationToken);
            return Result.Ok();
        }

        var fields = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var mismatch = result.Errors.Where(e => e.Code == nameof(IdentityErrorDescriber.PasswordMismatch)).ToArray();
        if (mismatch.Length > 0)
        {
            fields["currentPassword"] = ["The current password is incorrect."];
        }

        var others = result.Errors.Except(mismatch).Select(e => e.Description).ToArray();
        if (others.Length > 0)
        {
            fields["newPassword"] = others;
        }

        return Result.Fail(Errors.Validation("auth.password_change_failed", "The password could not be changed.", fields));
    }

    private async Task<IReadOnlyList<RoleAssignmentDto>> GetRolesAsync(Guid userId, CancellationToken cancellationToken) =>
        await RoleQueries.GetValidAsync(db, userId, clock.UtcNow, cancellationToken);

    private static AccountInfo? ToInfo(User? user) =>
        user is null ? null : new AccountInfo(user.Id, user.Email ?? string.Empty, user.FullName, user.IsActive, user.MustChangePassword);

    private (User User, string Hash) GetDummy()
    {
        lock (DummyLock)
        {
            if (_dummy is null)
            {
                var user = User.Create("dummy@invalid.example", "Dummy User", null, null);
                _dummy = (user, hasher.HashPassword(user, Guid.NewGuid().ToString("N")));
            }

            return _dummy.Value;
        }
    }
}
