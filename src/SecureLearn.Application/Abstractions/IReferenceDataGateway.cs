using SecureLearn.Application.Features.Departments;

namespace SecureLearn.Application.Abstractions;

/// <summary>Read-only port for the university's reference data (departments and their programmes).</summary>
public interface IReferenceDataGateway
{
    /// <summary>Departments that are not deleted, by code, each with its programmes that are not deleted, by code.</summary>
    Task<IReadOnlyList<DepartmentDto>> ListDepartmentsAsync(CancellationToken cancellationToken);
}
