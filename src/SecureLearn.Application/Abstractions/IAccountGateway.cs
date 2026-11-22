using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Auth;

namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Port for everything that needs ASP.NET Core Identity (user lookup, password checks and changes).
/// Implemented in Infrastructure so the Application layer never touches Identity or EF Core.
/// </summary>
public interface IAccountGateway
{
    Task<AccountInfo?> FindByEmailAsync(string email, CancellationToken cancellationToken);

    Task<AccountInfo?> FindByIdAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Checks the password and counts a failure towards lockout (5 failures, 15 minutes).</summary>
    Task<PasswordCheck> CheckPasswordAsync(Guid userId, string password, CancellationToken cancellationToken);

    /// <summary>Spends the same time as a real password check, so unknown/inactive accounts cannot be told apart by timing.</summary>
    void SimulatePasswordCheck(string password);

    /// <summary>Roles that are valid right now (global and per offering). For the UI only; the database decides access.</summary>
    Task<IReadOnlyList<RoleAssignmentDto>> GetRoleAssignmentsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Verifies the current password, applies the password rules, updates the security stamp and, in the same
    /// transaction, clears the "must change password" flag and the temporary-password expiry (D62).
    /// </summary>
    Task<Result> ChangePasswordAsync(Guid userId, string currentPassword, string newPassword, CancellationToken cancellationToken);
}
