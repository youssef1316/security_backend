using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Features.Departments;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Courses;

/// <summary>Read-only departments and programmes. The soft-delete filters hide deleted rows; nothing but id, code and name is selected.</summary>
internal sealed class ReferenceDataGateway(AppDbContext db) : IReferenceDataGateway
{
    public async Task<IReadOnlyList<DepartmentDto>> ListDepartmentsAsync(CancellationToken cancellationToken)
    {
        var departments = await db.Departments.AsNoTracking()
            .OrderBy(d => d.Code)
            .Select(d => new { d.Id, d.Code, d.Name })
            .ToListAsync(cancellationToken);
        var programmes = await db.Programmes.AsNoTracking()
            .OrderBy(p => p.Code)
            .Select(p => new { p.DepartmentId, Dto = new ProgrammeDto(p.Id, p.Code, p.Name) })
            .ToListAsync(cancellationToken);

        var byDepartment = programmes.ToLookup(p => p.DepartmentId, p => p.Dto);
        return departments.Select(d => new DepartmentDto(d.Id, d.Code, d.Name, byDepartment[d.Id].ToList())).ToList();
    }
}
