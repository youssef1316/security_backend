using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Courses;

/// <summary>
/// Course Director use cases: create a course, create an offering of it, list the offerings they direct.
/// Only a user who holds a valid GLOBAL CourseDirector role (checked in the database, not the cookie) may create anything.
/// <para>Where the "director" lives: <c>courses</c> has only <c>created_by</c>; <c>course_director_id</c> is a column of
/// <c>course_offerings</c>, and the S5 link needs a course-scope CourseDirector row whose <c>scope_id</c> is an OFFERING
/// (D4/D10). So a course creation links nobody yet, and creating an offering sets <c>course_director_id</c> = the caller and
/// adds that row in the same transaction (D54).</para>
/// </summary>
public sealed class CourseService(
    ICourseDirectorGateway gateway,
    IAuditLogger audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser)
{
    public async Task<Result<CourseDto>> CreateCourseAsync(CreateCourseRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<CourseDto>.Fail(Errors.Unauthorized());
        }

        if (!await gateway.IsActiveCourseDirectorAsync(actorId, cancellationToken))
        {
            return Result<CourseDto>.Fail(DirectorRequired());
        }

        var departmentId = request.DepartmentId!.Value;
        if (!await gateway.DepartmentExistsAsync(departmentId, cancellationToken))
        {
            return Result<CourseDto>.Fail(Errors.Validation(
                "department.not_found", "The department was not found.",
                Field("departmentId", "The department does not exist.")));
        }

        if (request.ProgrammeId is { } programmeId)
        {
            var programmeDepartment = await gateway.FindProgrammeDepartmentAsync(programmeId, cancellationToken);
            if (programmeDepartment is null)
            {
                return Result<CourseDto>.Fail(Errors.Validation(
                    "programme.not_found", "The programme was not found.",
                    Field("programmeId", "The programme does not exist.")));
            }

            if (programmeDepartment != departmentId)
            {
                return Result<CourseDto>.Fail(Errors.Validation(
                    "programme.department_mismatch", "The programme does not belong to the department.",
                    Field("programmeId", "The programme does not belong to this department.")));
            }
        }

        // Codes are stored upper-case so "cs101" and "CS101" cannot both exist as look-alikes.
        var code = request.Code!.Trim().ToUpperInvariant();
        if (await gateway.CourseCodeExistsAsync(code, cancellationToken))
        {
            return Result<CourseDto>.Fail(CodeTaken());
        }

        var course = Course.Create(
            departmentId, request.ProgrammeId, code, request.Title!, (short)request.Credits!.Value, request.Description, actorId);
        gateway.AddCourse(course);

        audit.Add(new AuditEntry(
            AuditActions.CourseCreate, actorId, "course", course.Id.ToString(),
            new Dictionary<string, object?>
            {
                ["code"] = course.Code,
                ["title"] = course.Title,
                ["credits"] = course.Credits,
                ["departmentId"] = course.DepartmentId,
                ["programmeId"] = course.ProgrammeId,
            }));

        // The unique index on code is the final word if two requests race.
        if (!await unitOfWork.TrySaveChangesAsync(cancellationToken))
        {
            return Result<CourseDto>.Fail(CodeTaken());
        }

        return Result<CourseDto>.Ok(
            new CourseDto(course.Id, course.DepartmentId, course.ProgrammeId, course.Code, course.Title, course.Credits, course.Description));
    }

    public async Task<Result<OfferingDto>> CreateOfferingAsync(Guid courseId, CreateOfferingRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<OfferingDto>.Fail(Errors.Unauthorized());
        }

        if (!await gateway.IsActiveCourseDirectorAsync(actorId, cancellationToken))
        {
            return Result<OfferingDto>.Fail(DirectorRequired());
        }

        // Only the director who created the course may add offerings to it. Someone else's course (or a missing or
        // deleted one) answers 404, exactly like "not linked", so the course id reveals nothing.
        var course = await gateway.FindCourseAsync(courseId, cancellationToken);
        if (course is null || course.CreatedBy != actorId)
        {
            return Result<OfferingDto>.Fail(Errors.NotFound("course.not_found", "The course was not found."));
        }

        var academicYear = request.AcademicYear!.Trim();
        var term = request.Term!.Trim();
        if (await gateway.OfferingExistsAsync(courseId, academicYear, term, cancellationToken))
        {
            return Result<OfferingDto>.Fail(OfferingTaken());
        }

        var offering = CourseOffering.Create(courseId, actorId, academicYear, term, request.StartDate!.Value, request.EndDate!.Value);
        gateway.AddOffering(offering);

        // The link row the S5 check needs next to course_director_id (same save, so both exist or neither does).
        if (!await gateway.AddOfferingDirectorRoleAsync(actorId, offering.Id, actorId, cancellationToken))
        {
            return Result<OfferingDto>.Fail(Errors.NotFound("role.not_found", "The role was not found."));
        }

        audit.Add(new AuditEntry(
            AuditActions.OfferingCreate, actorId, "offering", offering.Id.ToString(),
            new Dictionary<string, object?>
            {
                ["courseId"] = courseId,
                ["courseDirectorId"] = actorId,
                ["academicYear"] = offering.AcademicYear,
                ["term"] = offering.Term,
                ["startDate"] = offering.StartDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                ["endDate"] = offering.EndDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            }));
        audit.Add(new AuditEntry(
            AuditActions.RoleAssign, actorId, "offering", offering.Id.ToString(),
            new Dictionary<string, object?> { ["role"] = RoleNames.CourseDirector, ["userId"] = actorId, ["scope"] = "course" }));

        if (!await unitOfWork.TrySaveChangesAsync(cancellationToken))
        {
            return Result<OfferingDto>.Fail(OfferingTaken());
        }

        return Result<OfferingDto>.Ok(new OfferingDto(
            offering.Id, courseId, course.Code, course.Title, offering.AcademicYear, offering.Term, offering.StartDate, offering.EndDate));
    }

    public async Task<Result<PagedResult<OfferingDto>>> ListDirectedOfferingsAsync(ListOfferingsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<PagedResult<OfferingDto>>.Fail(Errors.Unauthorized());
        }

        var page = await gateway.ListDirectedOfferingsAsync(
            actorId, PagedResult<OfferingDto>.ClampPage(query.Page), PagedResult<OfferingDto>.ClampPageSize(query.PageSize), cancellationToken);
        return Result<PagedResult<OfferingDto>>.Ok(page);
    }

    private static Error DirectorRequired() =>
        Errors.Forbidden("course_director.required", "Only an active Course Director can do this.");

    private static Error CodeTaken() =>
        Errors.Conflict("course.code_taken", "A course with this code already exists.");

    private static Error OfferingTaken() =>
        Errors.Conflict("offering.exists", "This course already has an offering for that academic year and term.");

    private static Dictionary<string, string[]> Field(string name, string message) =>
        new(StringComparer.Ordinal) { [name] = [message] };
}
