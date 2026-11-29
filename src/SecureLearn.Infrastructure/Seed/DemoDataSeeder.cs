using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Features.Auth;
using SecureLearn.Application.Features.Uploads;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Seed;

/// <summary>
/// Development-only demo world for hand testing (for example from Flutter): one account per role (Student, TA, Lecturer,
/// Course Director, Students Admin; the System Admin is the bootstrap account, never a second one) and one sample course
/// with one offering, staffed and with one enrolled student, one assignment, one visible material and one announcement.
/// <list type="bullet">
/// <item>Development ONLY, and only when seeding is on (the caller checks <c>Seeding:RunAtStartup</c>, D28) AND the flag
/// <c>Seeding:DemoAccounts</c> is true (D108; a missing value means false, so a fresh checkout creates no demo accounts).</item>
/// <item>Every account gets the password from the user-secret <c>Seeding:DemoPassword</c> (there is NO default value anywhere).
/// Missing secret: a warning and nothing is created. The password is checked against every password rule BEFORE anything is
/// created; a failure logs the rule CODES only. It is never logged.</item>
/// <item>Every account is flagged "must change password" with the standard 72 h expiry (D61 to D65).</item>
/// <item>Idempotent: people are matched by e-mail, the course by code, everything else by its natural key; existing rows are
/// never changed (an existing demo password is not reset).</item>
/// <item>Respects D44: the student is never staff on the same offering (nobody holds two of these roles).</item>
/// </list>
/// </summary>
internal sealed class DemoDataSeeder(
    UserManager<User> users,
    RoleManager<Role> roles,
    AppDbContext db,
    IClock clock,
    IConfiguration configuration,
    IHostEnvironment environment,
    IFileStorage storage,
    ILogger<DemoDataSeeder> logger)
{
    public const string PasswordSetting = "Seeding:DemoPassword";
    public const string EnabledSetting = "Seeding:DemoAccounts";
    public const string CourseCode = "DEMO101";
    public const string DepartmentCode = "CS";
    public const string Term = Domain.Common.Semester.Semester1;
    public const string AssignmentTitle = "Demo assignment 1";
    public const string MaterialTitle = "Welcome (demo material)";
    public const string AnnouncementTitle = "Welcome to the demo course";

    public const string StudentEmail = "student@example.com";
    public const string TaEmail = "ta@example.com";
    public const string LecturerEmail = "lecturer@example.com";
    public const string DirectorEmail = "director@example.com";
    public const string StudentsAdminEmail = "studentsadmin@example.com";

    private sealed record Person(string Role, string Email, string FullName, string? UniversityId);

    // One person per role. The full names are plain words; the password must not contain any of them or the e-mail parts
    // (the normal password rules), so avoid "demo", "student", "lecturer", "director" and so on in the password.
    private static readonly Person[] People =
    [
        new(RoleNames.Student, StudentEmail, "Demo Student", "DEMO-STU"),
        new(RoleNames.TA, TaEmail, "Demo Teaching Assistant", "DEMO-TA"),
        new(RoleNames.Lecturer, LecturerEmail, "Demo Lecturer", "DEMO-LEC"),
        new(RoleNames.CourseDirector, DirectorEmail, "Demo Course Director", null),
        new(RoleNames.StudentsAdmin, StudentsAdminEmail, "Demo Students Admin", null),
    ];

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        if (!environment.IsDevelopment())
        {
            return; // demo accounts must never exist outside a developer machine
        }

        // D108: off unless asked for. A missing or non-boolean value means off (TryParse, so a typo cannot crash startup).
        if (!bool.TryParse(configuration[EnabledSetting], out var enabled) || !enabled)
        {
            return;
        }

        var password = configuration[PasswordSetting];
        if (string.IsNullOrEmpty(password))
        {
            // The name of the setting only, never a value.
            logger.LogWarning("{Setting} is not set, so no demo data was created.", PasswordSetting);
            return;
        }

        // ---- Everything the demo needs must exist before anything is created (all or nothing for the start). ----
        var roleIds = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var person in People)
        {
            var role = await roles.FindByNameAsync(person.Role)
                ?? throw new InvalidOperationException("Roles must be seeded before the demo data.");
            roleIds[person.Role] = role.Id;
        }

        var departmentId = await db.Departments.AsNoTracking()
            .Where(d => d.Code == DepartmentCode)
            .Select(d => (Guid?)d.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (departmentId is null)
        {
            logger.LogWarning("Demo department {Code} does not exist (the demo reference data must be seeded first), so no demo data was created.", DepartmentCode);
            return;
        }

        if (!await PasswordPassesRulesAsync(password, cancellationToken))
        {
            return;
        }

        // ---- People ----
        var ids = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var person in People)
        {
            // The Course Director needs a profile department: new courses take it (the client no longer sends one).
            var personDepartment = person.Role == RoleNames.CourseDirector ? departmentId : null;
            var id = await EnsurePersonAsync(person, password, roleIds[person.Role], personDepartment, cancellationToken);
            if (id is null)
            {
                return; // the warning explains why; the half-made demo is not continued
            }

            ids[person.Role] = id.Value;
        }

        await db.SaveChangesAsync(cancellationToken);

        // ---- Course, offering, staff, enrolment, content ----
        var director = ids[RoleNames.CourseDirector];
        var lecturer = ids[RoleNames.Lecturer];
        var offeringId = await EnsureCourseAndOfferingAsync(departmentId.Value, director, roleIds, cancellationToken);

        await EnsureCourseRoleAsync(ids[RoleNames.TA], roleIds[RoleNames.TA], offeringId, director, cancellationToken);
        await EnsureCourseRoleAsync(lecturer, roleIds[RoleNames.Lecturer], offeringId, director, cancellationToken);
        await EnsureEnrolmentAsync(ids[RoleNames.Student], ids[RoleNames.StudentsAdmin], offeringId, roleIds, cancellationToken);

        if (!await db.Assignments.IgnoreQueryFilters().AnyAsync(a => a.OfferingId == offeringId && a.Title == AssignmentTitle, cancellationToken))
        {
            db.Assignments.Add(Assignment.Create(
                offeringId, AssignmentTitle, "Write a short note about what you learned. This is demo data.",
                clock.UtcNow.AddDays(14), 100m, lecturer));
        }

        if (!await db.Announcements.IgnoreQueryFilters().AnyAsync(a => a.OfferingId == offeringId && a.Title == AnnouncementTitle, cancellationToken))
        {
            db.Announcements.Add(Announcement.Publish(
                offeringId, lecturer, AnnouncementTitle, "This course only exists for local testing.", clock.UtcNow));
        }

        string? storedKey = null;
        if (!await db.CourseMaterials.IgnoreQueryFilters().AnyAsync(m => m.OfferingId == offeringId && m.Title == MaterialTitle, cancellationToken))
        {
            var (key, size, sha256) = await StoreSampleFileAsync(offeringId, cancellationToken);
            storedKey = key;
            db.CourseMaterials.Add(CourseMaterial.Upload(
                offeringId, lecturer, MaterialTitle, key, AllowedFileTypes.ForExtension(".txt")!.ContentType, size, sha256, visibleFrom: null));
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            if (storedKey is not null)
            {
                await storage.DeleteAsync(storedKey); // no orphan file when the rows could not be saved
            }

            throw;
        }

        foreach (var person in People)
        {
            logger.LogInformation("Demo account ready: {Role} {Email}", person.Role, person.Email);
        }

        logger.LogInformation(
            "Demo offering {OfferingId} ({Course}) is ready. Use the bootstrap System Admin as the System Admin. Every demo account must change its password at first login, within {Hours} hours.",
            offeringId, CourseCode, (int)TemporaryPasswordPolicy.Lifetime.TotalHours);
    }

    // The same check the bootstrap admin gets: all password validators, for every account that does not exist yet.
    private async Task<bool> PasswordPassesRulesAsync(string password, CancellationToken cancellationToken)
    {
        var failedRules = new List<string>();
        foreach (var person in People)
        {
            if (await FindAnyUserAsync(person.Email, cancellationToken) is not null)
            {
                continue; // already there: its password is never touched
            }

            var prototype = User.Create(person.Email, person.FullName, person.UniversityId, departmentId: null);
            foreach (var validator in users.PasswordValidators)
            {
                var check = await validator.ValidateAsync(users, prototype, password);
                failedRules.AddRange(check.Errors.Select(e => e.Code));
            }
        }

        if (failedRules.Count == 0)
        {
            return true;
        }

        // Rule codes only (for example PasswordTooShort), never the password.
        logger.LogWarning(
            "{Setting} does not meet the password rules, so no demo data was created. Failed rules: {Rules}",
            PasswordSetting, string.Join(", ", failedRules.Distinct(StringComparer.Ordinal)));
        return false;
    }

    private Task<User?> FindAnyUserAsync(string email, CancellationToken cancellationToken)
    {
        var normalized = users.NormalizeEmail(email);
        return db.Users.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedEmail == normalized, cancellationToken);
    }

    private async Task<Guid?> EnsurePersonAsync(Person person, string password, Guid roleId, Guid? departmentId, CancellationToken cancellationToken)
    {
        var existing = await FindAnyUserAsync(person.Email, cancellationToken);
        Guid id;
        if (existing is not null)
        {
            if (existing.DeletedAt is not null)
            {
                logger.LogWarning("The demo account {Email} was deleted earlier; the demo data was not created.", person.Email);
                return null;
            }

            id = existing.Id;

            // A demo director created before courses took the profile department has none: give it one (only when empty).
            if (departmentId is not null && existing.DepartmentId is null)
            {
                var tracked = await db.Users.FirstAsync(u => u.Id == id, cancellationToken);
                tracked.UpdateProfile(tracked.FullName, tracked.UniversityId, departmentId);
            }
        }
        else
        {
            var user = User.Create(person.Email, person.FullName, person.UniversityId, departmentId);
            user.RequireInitialPasswordChange(clock.UtcNow + TemporaryPasswordPolicy.Lifetime);
            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded)
            {
                // Rule codes only. The rules were checked first, so this means something else is wrong (for example a taken university id).
                logger.LogWarning(
                    "Could not create the demo account {Email}: {Codes}. The demo data was not completed.",
                    person.Email, string.Join(", ", created.Errors.Select(e => e.Code)));
                return null;
            }

            id = user.Id;
        }

        // The global marker role (Student / TA / Lecturer / CourseDirector / StudentsAdmin) the policies read.
        if (!await db.UserRoles.AnyAsync(
                ur => ur.UserId == id && ur.RoleId == roleId && ur.ScopeId == UserRole.GlobalScopeId, cancellationToken))
        {
            db.UserRoles.Add(UserRole.Global(id, roleId, assignedBy: null, validFrom: clock.UtcNow));
        }

        return id;
    }

    private async Task<Guid> EnsureCourseAndOfferingAsync(
        Guid departmentId, Guid directorId, Dictionary<string, Guid> roleIds, CancellationToken cancellationToken)
    {
        var course = await db.Courses.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Code == CourseCode, cancellationToken);
        if (course is null)
        {
            course = Course.Create(departmentId, null, CourseCode, "Demo Course", 10, "A sample course for local testing.", directorId);
            db.Courses.Add(course);
        }

        // Academic year that contains "now": it starts in September.
        var now = clock.UtcNow;
        var startYear = now.Month >= 8 ? now.Year : now.Year - 1;
        var academicYear = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{startYear}/{(startYear + 1) % 100:D2}");

        var offering = await db.CourseOfferings.FirstOrDefaultAsync(
            o => o.CourseId == course.Id && o.AcademicYear == academicYear && o.Term == Term, cancellationToken);
        if (offering is null)
        {
            offering = CourseOffering.Create(course.Id, directorId, academicYear, Term); // dates come from the semester
            db.CourseOfferings.Add(offering);
        }

        // D54: the director's course-scope row is what makes the offering "linked" for them (both parts are needed).
        await EnsureCourseRoleAsync(directorId, roleIds[RoleNames.CourseDirector], offering.Id, directorId, cancellationToken);
        return offering.Id;
    }

    private async Task EnsureCourseRoleAsync(Guid userId, Guid roleId, Guid offeringId, Guid assignedBy, CancellationToken cancellationToken)
    {
        if (!await db.UserRoles.AnyAsync(ur => ur.UserId == userId && ur.RoleId == roleId && ur.ScopeId == offeringId, cancellationToken))
        {
            db.UserRoles.Add(UserRole.ForOffering(userId, roleId, offeringId, assignedBy, clock.UtcNow, validUntil: null));
        }
    }

    private async Task EnsureEnrolmentAsync(
        Guid studentId, Guid enrolledBy, Guid offeringId, Dictionary<string, Guid> roleIds, CancellationToken cancellationToken)
    {
        // D44: never enrol someone who is staff (TA or Lecturer) on this offering.
        var taId = roleIds[RoleNames.TA];
        var lecturerId = roleIds[RoleNames.Lecturer];
        if (await db.UserRoles.AnyAsync(
                ur => ur.UserId == studentId && ur.ScopeId == offeringId && (ur.RoleId == taId || ur.RoleId == lecturerId), cancellationToken))
        {
            logger.LogWarning("The demo student is staff on the demo offering, so (D44) the demo student was not enrolled.");
            return;
        }

        if (!await db.Enrolments.AnyAsync(e => e.StudentId == studentId && e.OfferingId == offeringId, cancellationToken))
        {
            db.Enrolments.Add(Enrolment.Enrol(studentId, offeringId, enrolledBy, clock.UtcNow));
        }
    }

    // A tiny plain-text file through the same storage the upload route uses: staged (counted + hashed), then committed
    // under a server-made key. Visible to students at once (visible_from null).
    private async Task<(string Key, long Size, string Sha256)> StoreSampleFileAsync(Guid offeringId, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes("Welcome to the SecureLearn demo course.\nThis file was created by the development demo seeder.\n");
        await using var stream = new MemoryStream(bytes);
        var staged = (await storage.StageAsync(stream, bytes.Length + 1, cancellationToken)).File
            ?? throw new InvalidOperationException("The demo file could not be staged.");
        var key = StorageKeys.ForOffering(offeringId);
        await storage.CommitAsync(staged, key, cancellationToken);
        return (key, staged.SizeBytes, staged.Sha256);
    }
}
