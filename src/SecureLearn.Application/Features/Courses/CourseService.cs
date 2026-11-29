using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Domain.Constants;
using SecureLearn.Application.Features.Enrolments;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Features.Courses;

/// <summary>
/// Course Director use cases: create a course, create an offering of it (any course of their own department, D104), list the offerings they direct.
/// Only a user who holds a valid GLOBAL CourseDirector role (checked in the database, not the cookie) may create anything.
/// <para>Where the "director" lives: <c>courses</c> has only <c>created_by</c>; <c>course_director_id</c> is a column of
/// <c>course_offerings</c>, and the S5 link needs a course-scope CourseDirector row whose <c>scope_id</c> is an OFFERING
/// (D4/D10). So a course creation links nobody yet, and creating an offering sets <c>course_director_id</c> = the caller and
/// adds that row in the same transaction (D54).</para>
/// <para>A new offering also enrols the course's department's students automatically, in the same transaction (D109).</para>
/// </summary>
public sealed class CourseService(
    ICourseDirectorGateway gateway,
    IAuditLogger audit,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    DepartmentAutoEnrolment autoEnrolment)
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

        // The department is the director's own profile department, taken on the server (the client cannot send one).
        // No department on the profile, or one that no longer exists (soft-deleted): the director cannot create courses.
        if (await gateway.FindUserDepartmentAsync(actorId, cancellationToken) is not { } departmentId
            || !await gateway.DepartmentExistsAsync(departmentId, cancellationToken))
        {
            return Result<CourseDto>.Fail(Errors.Unprocessable(
                "course_director.no_department", "Your account has no department yet. Ask a System Admin to set one before creating courses."));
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

        // A director may add offerings to any course of THEIR OWN profile department (D104, so an inherited course can get
        // next year's offering). A missing or deleted course, a course of another department, or a director without a
        // (still existing) department all answer 404, exactly like "not linked", so the course id reveals nothing.
        var course = await gateway.FindCourseAsync(courseId, cancellationToken);
        if (course is null
            || await gateway.FindUserDepartmentAsync(actorId, cancellationToken) is not { } departmentId
            || departmentId != course.DepartmentId
            || !await gateway.DepartmentExistsAsync(departmentId, cancellationToken))
        {
            return Result<OfferingDto>.Fail(Errors.NotFound("course.not_found", "The course was not found."));
        }

        var academicYear = request.AcademicYear!.Trim();
        var term = request.Term!.Trim();
        if (await gateway.OfferingExistsAsync(courseId, academicYear, term, cancellationToken))
        {
            return Result<OfferingDto>.Fail(OfferingTaken());
        }

        // One transaction: the offering, its director link, the audit rows and the automatic enrolments (D109) are stored together or not at all.
        await using var transaction = await unitOfWork.BeginTransactionAsync(cancellationToken);

        // The dates come from the semester (Semester.Dates); the client never sends them.
        var offering = CourseOffering.Create(courseId, actorId, academicYear, term);
        if (request.PassingGrade is { } passingGrade)
        {
            offering.SetPassingGrade(passingGrade);
        }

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
                ["passingGrade"] = offering.PassingGrade,
            }));
        audit.Add(new AuditEntry(
            AuditActions.RoleAssign, actorId, "offering", offering.Id.ToString(),
            new Dictionary<string, object?> { ["role"] = RoleNames.CourseDirector, ["userId"] = actorId, ["scope"] = "course" }));

        // D109: every active student of the COURSE's department (not of the creator's: directors change on handover) is enrolled.
        // The director himself is left out (staff, D44 / D70). Takes the offering's advisory lock (D59) first.
        await autoEnrolment.EnrolDepartmentIntoNewOfferingAsync(
            offering.Id, offering.EndDate, course.DepartmentId, actorId, actorId, cancellationToken);

        if (!await unitOfWork.TrySaveChangesAsync(cancellationToken))
        {
            return Result<OfferingDto>.Fail(OfferingTaken());
        }

        await transaction.CommitAsync(cancellationToken);
        return Result<OfferingDto>.Ok(ToDto(offering, course));
    }

    /// <summary>
    /// Course Director: change the pass mark of an offering they direct. The caller's link to the offering was already
    /// checked on the route (<c>[RequireCourseAction]</c>: 404 not linked); the offering is loaded from the database again here.
    /// </summary>
    public async Task<Result<OfferingDto>> ChangePassingGradeAsync(Guid offeringId, UpdatePassingGradeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (currentUser.UserId is not { } actorId)
        {
            return Result<OfferingDto>.Fail(Errors.Unauthorized());
        }

        var offering = await gateway.FindOfferingForUpdateAsync(offeringId, cancellationToken);
        var course = offering is null ? null : await gateway.FindCourseAsync(offering.CourseId, cancellationToken);
        if (offering is null || course is null || offering.CourseDirectorId != actorId)
        {
            return Result<OfferingDto>.Fail(Errors.NotFound("offering.not_found", "The offering was not found."));
        }

        var before = offering.PassingGrade;
        offering.SetPassingGrade(request.PassingGrade!.Value); // the domain re-checks 0..100 (DomainException -> 400)
        audit.Add(new AuditEntry(
            AuditActions.OfferingPassingGradeChange, actorId, "offering", offering.Id.ToString(),
            new Dictionary<string, object?> { ["passingGrade"] = offering.PassingGrade },
            new Dictionary<string, object?> { ["passingGrade"] = before }));
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result<OfferingDto>.Ok(ToDto(offering, course));
    }

    private static OfferingDto ToDto(CourseOffering offering, CourseRef course) => new(
        offering.Id, offering.CourseId, course.Code, course.Title, offering.AcademicYear, offering.Term, offering.StartDate, offering.EndDate,
        offering.PassingGrade, offering.WeekCount, OfferingWeekDto.For(offering.StartDate, offering.WeekCount));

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
