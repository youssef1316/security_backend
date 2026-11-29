using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Features.Admin;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// System Admin: accounts, privileged roles and forced logout. Role policy <c>SystemAdmin</c> on the whole controller
/// (no course scope: the System Admin has no academic access). CSRF is checked on every POST/PATCH/DELETE by the global filter.
/// </summary>
[ApiController]
[Route("api/admin/users")]
[Authorize(Policy = Policies.SystemAdmin)]
public sealed class AdminUsersController(AdminUserService users, AdminRoleService roles) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] ListUsersQuery query, CancellationToken cancellationToken) =>
        (await users.ListAsync(query, cancellationToken)).ToActionResult(this);

    /// <summary>Creates an account with a random temporary password and returns it ONCE (must be changed at first login). 201.</summary>
    [HttpPost]
    public async Task<IActionResult> Create(CreateUserRequest request, CancellationToken cancellationToken) =>
        (await users.CreateAsync(request, cancellationToken))
        .ToActionResult(this, created => StatusCode(StatusCodes.Status201Created, created));

    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateUserRequest request, CancellationToken cancellationToken) =>
        (await users.UpdateAsync(id, request, cancellationToken)).ToActionResult(this);

    /// <summary>Soft delete (D107): ends every role, revokes every session, keeps the email and university id taken. 204. Not for yourself.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken) =>
        (await users.DeleteAsync(id, cancellationToken)).ToActionResult(this);

    [HttpPost("{id:guid}/roles")]
    public async Task<IActionResult> AssignRole(Guid id, AssignRoleRequest request, CancellationToken cancellationToken) =>
        (await roles.AssignAsync(id, request, cancellationToken)).ToActionResult(this);

    [HttpDelete("{id:guid}/roles/{role}")]
    public async Task<IActionResult> RevokeRole(Guid id, string role, CancellationToken cancellationToken) =>
        (await roles.RevokeAsync(id, role, cancellationToken)).ToActionResult(this);

    /// <summary>New random temporary password for an existing account (returned once); ends the user's sessions. Not for yourself.</summary>
    [HttpPost("{id:guid}/temporary-password")]
    public async Task<IActionResult> ResetTemporaryPassword(Guid id, CancellationToken cancellationToken) =>
        (await users.ResetTemporaryPasswordAsync(id, cancellationToken)).ToActionResult(this);

    [HttpPost("{id:guid}/sessions/revoke")]
    public async Task<IActionResult> RevokeSessions(Guid id, CancellationToken cancellationToken) =>
        (await users.RevokeSessionsAsync(id, cancellationToken)).ToActionResult(this);
}
