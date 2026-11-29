using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;

namespace SecureLearn.Application.Features.Gradebook;

/// <summary>
/// The read-only gradebook of one offering (TA, Lecturer, Course Director). The caller's right to the offering and to
/// <c>ViewGradebook</c> is decided BEFORE this runs (role policy + <c>[RequireCourseAction]</c>: 404 not linked, 403 not allowed).
/// <para><b>Drafts.</b> Whether draft marks are included is decided here from the caller's roles ON THIS OFFERING in the database
/// (a valid TA / Lecturer link = <c>AssignGrade</c>), never from a request value. A Course Director is never staff on the same
/// offering's grading and only works with published grades, so for them drafts are not even read from the database.</para>
/// Reads are not audited (design decision D102).
/// </summary>
public sealed class GradebookService(IGradebookGateway gateway, ICourseAccessService access, ICurrentUser currentUser, IClock clock)
{
    public async Task<Result<GradebookDto>> GetAsync(Guid offeringId, PageQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (currentUser.UserId is not { } userId)
        {
            return Result<GradebookDto>.Fail(Errors.Unauthorized());
        }

        var includeDrafts = await access.CheckAsync(userId, offeringId, CourseAction.AssignGrade, cancellationToken) == CourseAccessDecision.Allowed;

        var page = PagedResult<GradebookStudentDto>.ClampPage(query.Page);
        var pageSize = PagedResult<GradebookStudentDto>.ClampPageSize(query.PageSize);
        var data = await gateway.GetAsync(offeringId, includeDrafts, page, pageSize, cancellationToken);
        if (data is null)
        {
            return Result<GradebookDto>.Fail(Errors.NotFound("offering.not_found", "The offering was not found."));
        }

        var now = clock.UtcNow;
        var marksByStudent = data.Marks.ToLookup(m => m.StudentId);
        var rows = data.Students.Items.Select(student =>
        {
            var outcome = GradebookCalculator.Calculate(data.Assignments, marksByStudent[student.StudentId], data.PassingGrade, includeDrafts, now);
            return new GradebookStudentDto(student.StudentId, student.DisplayName, outcome.Cells, outcome.OverallPercent, outcome.IsProvisional, outcome.Result);
        }).ToList();

        return Result<GradebookDto>.Ok(new GradebookDto(
            offeringId, data.PassingGrade, data.Assignments, new PagedResult<GradebookStudentDto>(rows, data.Students.Page, data.Students.PageSize, data.Students.TotalCount)));
    }
}
