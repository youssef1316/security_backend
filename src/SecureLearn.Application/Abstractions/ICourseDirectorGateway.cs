using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Courses;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Port for the Course Director's academic data: courses, offerings and the course-scope CourseDirector row that links a
/// director to an offering (S5 rule: <c>course_director_id</c> AND a valid course-scope row). Implemented in Infrastructure.
/// <para>Writes only change tracked state and do NOT save: the service saves once, together with the audit rows.</para>
/// </summary>
public interface ICourseDirectorGateway
{
    /// <summary>True when the user is active and holds a valid GLOBAL CourseDirector role right now (read from the database, not the cookie).</summary>
    Task<bool> IsActiveCourseDirectorAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The department on the user's own profile (<c>users.department_id</c>), or null when none is set. A new course takes it, never the client.</summary>
    Task<Guid?> FindUserDepartmentAsync(Guid userId, CancellationToken cancellationToken);

    Task<bool> DepartmentExistsAsync(Guid departmentId, CancellationToken cancellationToken);

    /// <summary>The department a (not deleted) programme belongs to, or null when the programme does not exist.</summary>
    Task<Guid?> FindProgrammeDepartmentAsync(Guid programmeId, CancellationToken cancellationToken);

    /// <summary>True when the code is taken, also by a soft-deleted course (D14).</summary>
    Task<bool> CourseCodeExistsAsync(string code, CancellationToken cancellationToken);

    void AddCourse(Course course);

    /// <summary>The course when it exists and is not deleted.</summary>
    Task<CourseRef?> FindCourseAsync(Guid courseId, CancellationToken cancellationToken);

    /// <summary>True when an offering of this course already exists for the academic year and term.</summary>
    Task<bool> OfferingExistsAsync(Guid courseId, string academicYear, string term, CancellationToken cancellationToken);

    void AddOffering(CourseOffering offering);

    /// <summary>The tracked offering (to change its passing grade), or null when it does not exist or its course is deleted.</summary>
    Task<CourseOffering?> FindOfferingForUpdateAsync(Guid offeringId, CancellationToken cancellationToken);

    /// <summary>Adds (or reinstates) the course-scope CourseDirector row for the offering. False when the role is not seeded. Tracked, not saved.</summary>
    Task<bool> AddOfferingDirectorRoleAsync(Guid userId, Guid offeringId, Guid assignedBy, CancellationToken cancellationToken);

    /// <summary>Offerings the user directs right now: <c>course_director_id</c> is the user AND the course-scope row is valid AND the course is not deleted.</summary>
    Task<PagedResult<OfferingDto>> ListDirectedOfferingsAsync(Guid userId, int page, int pageSize, CancellationToken cancellationToken);
}
