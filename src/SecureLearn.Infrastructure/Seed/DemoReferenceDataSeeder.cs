using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Seed;

/// <summary>
/// Development-only sample departments and programmes (D56). There are NO write endpoints for them; the read-only
/// <c>GET /api/departments</c> (D66) lists them. Their ids are also logged at startup.
/// Does nothing outside the Development environment, and is idempotent (rows are matched by their unique code, deleted
/// rows included, so a code is never created twice). The caller (<see cref="SeedingExtensions"/>) also requires
/// <c>Seeding:RunAtStartup</c>.
/// </summary>
internal sealed class DemoReferenceDataSeeder(
    AppDbContext db,
    IClock clock,
    IHostEnvironment environment,
    ILogger<DemoReferenceDataSeeder> logger)
{
    private static readonly (string Code, string Name, string Faculty)[] Departments =
    [
        ("CS", "Computer Science", "Faculty of Science"),
        ("EE", "Electrical Engineering", "Faculty of Engineering"),
        ("BUS", "Business Studies", "Faculty of Business"),
    ];

    private static readonly (string Code, string Name, ProgrammeLevel Level, string Department)[] Programmes =
    [
        ("BSC-CS", "BSc Computer Science", ProgrammeLevel.UG, "CS"),
        ("MSC-CS", "MSc Computer Science", ProgrammeLevel.PGT, "CS"),
        ("BENG-EE", "BEng Electrical Engineering", ProgrammeLevel.UG, "EE"),
        ("BBA", "BA Business Administration", ProgrammeLevel.UG, "BUS"),
    ];

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment())
        {
            return; // reference data for production comes from the university, never from a seeder
        }

        var departmentIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var (code, name, faculty) in Departments)
        {
            var existing = await db.Departments.IgnoreQueryFilters().AsNoTracking()
                .Where(d => d.Code == code).Select(d => (Guid?)d.Id).FirstOrDefaultAsync(cancellationToken);
            if (existing is { } id)
            {
                departmentIds[code] = id;
                continue;
            }

            var department = Department.Create(code, name, faculty, clock.UtcNow);
            db.Departments.Add(department);
            departmentIds[code] = department.Id;
        }

        foreach (var (code, name, level, departmentCode) in Programmes)
        {
            if (!await db.Programmes.IgnoreQueryFilters().AnyAsync(p => p.Code == code, cancellationToken))
            {
                db.Programmes.Add(Programme.Create(departmentIds[departmentCode], code, name, level));
            }
        }

        await db.SaveChangesAsync(cancellationToken);

        // Ids are not secrets; handy when calling POST /api/courses by hand (GET /api/departments lists them too, D66).
        foreach (var (code, id) in departmentIds)
        {
            logger.LogInformation("Demo department {DepartmentCode} has id {DepartmentId}.", code, id);
        }

        var programmeRows = await db.Programmes.AsNoTracking().OrderBy(p => p.Code)
            .Select(p => new { p.Code, p.Id }).ToListAsync(cancellationToken);
        foreach (var row in programmeRows)
        {
            logger.LogInformation("Demo programme {ProgrammeCode} has id {ProgrammeId}.", row.Code, row.Id);
        }
    }
}
