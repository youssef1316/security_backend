using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;

namespace SecureLearn.Application.Features.Departments;

/// <summary>
/// Read-only list of departments with their programmes (D66), so a Course Director can fill the "create course" form and a
/// System Admin the department of a new account. The role gate is the policy on the route; there is no write use case.
/// </summary>
public sealed class DepartmentService(IReferenceDataGateway gateway)
{
    public async Task<Result<IReadOnlyList<DepartmentDto>>> ListAsync(CancellationToken cancellationToken) =>
        Result<IReadOnlyList<DepartmentDto>>.Ok(await gateway.ListDepartmentsAsync(cancellationToken));
}
