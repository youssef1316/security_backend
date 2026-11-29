using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Features.Admin;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// Students Admin: manages STUDENT accounts only (D101): list, create, patch (profile, deactivate / reactivate), new
/// temporary password and forced logout. Same use cases as the System Admin's <c>api/admin/users</c> routes, run in the
/// "students" scope: a target that is not a student account answers <c>404 student_account.not_found</c>. No role routes.
/// Role policy only (no course scope: the Students Admin has no academic access). CSRF is checked by the global filter.
/// </summary>
[ApiController]
[Route("api/students-admin/students/accounts")]
[Authorize(Policy = Policies.StudentsAdmin)]
public sealed class StudentsAdminAccountsController(AdminUserService users) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] ListUsersQuery query, CancellationToken cancellationToken) =>
        (await users.ListStudentAccountsAsync(query, cancellationToken)).ToActionResult(this);

    /// <summary>Creates a student account (the server always gives the Student role) with a random temporary password, returned ONCE. 201.</summary>
    [HttpPost]
    public async Task<IActionResult> Create(CreateStudentAccountRequest request, CancellationToken cancellationToken) =>
        (await users.CreateStudentAccountAsync(request, cancellationToken))
        .ToActionResult(this, created => StatusCode(StatusCodes.Status201Created, created));

    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateUserRequest request, CancellationToken cancellationToken) =>
        (await users.UpdateStudentAccountAsync(id, request, cancellationToken)).ToActionResult(this);

    /// <summary>New random temporary password for a student (returned once); ends the student's sessions.</summary>
    [HttpPost("{id:guid}/temporary-password")]
    public async Task<IActionResult> ResetTemporaryPassword(Guid id, CancellationToken cancellationToken) =>
        (await users.ResetStudentTemporaryPasswordAsync(id, cancellationToken)).ToActionResult(this);

    [HttpPost("{id:guid}/sessions/revoke")]
    public async Task<IActionResult> RevokeSessions(Guid id, CancellationToken cancellationToken) =>
        (await users.RevokeStudentSessionsAsync(id, cancellationToken)).ToActionResult(this);
}
