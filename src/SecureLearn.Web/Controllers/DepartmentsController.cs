using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SecureLearn.Application.Features.Departments;
using SecureLearn.Web.Authorization;
using SecureLearn.Web.Extensions;

namespace SecureLearn.Web.Controllers;

/// <summary>
/// Read-only list of departments with their programmes (id, code, name). Course Director (course form) and System Admin
/// (account form). There is no create, edit or delete route: reference data is not managed through the API (D56, D66).
/// </summary>
[ApiController]
[Route("api/departments")]
[Authorize(Policy = Policies.DepartmentReader)]
public sealed class DepartmentsController(DepartmentService departments) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken) =>
        (await departments.ListAsync(cancellationToken)).ToActionResult(this);
}
