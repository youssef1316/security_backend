using Microsoft.EntityFrameworkCore;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Gradebook;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;

namespace SecureLearn.Infrastructure.Content;

/// <summary>
/// The gradebook read behind <see cref="IGradebookGateway"/>: four bounded queries (offering, assignments, the offering's students, marks of the requested page), so the number of queries does not grow with the number of students. All reads are no-tracking and scoped by
/// the offering id. When the caller may not see drafts, draft grades are filtered out in the query itself, so a draft mark cannot leave the
/// database by a mapping mistake.
/// </summary>
internal sealed class GradebookGateway(AppDbContext db) : IGradebookGateway
{
    public async Task<GradebookData?> GetAsync(Guid offeringId, bool includeDrafts, int page, int pageSize, CancellationToken cancellationToken)
    {
        var passingGrade = await db.CourseOfferings.AsNoTracking()
            .Where(o => o.Id == offeringId)
            .Select(o => (decimal?)o.PassingGrade)
            .FirstOrDefaultAsync(cancellationToken);
        if (passingGrade is null)
        {
            return null;
        }

        // The soft-delete filter on assignments leaves out deleted ones.
        var assignments = await db.Assignments.AsNoTracking()
            .Where(a => a.OfferingId == offeringId)
            .OrderBy(a => a.DueAt).ThenBy(a => a.Title).ThenBy(a => a.Id)
            .Select(a => new GradebookAssignmentDto(a.Id, a.Title, a.MaxMark, a.IsGraded, a.WeightPercent, a.DueAt))
            .ToListAsync(cancellationToken);

        // Active and completed students only (D43); a soft-deleted account keeps its row (IgnoreQueryFilters), like the staff lists.
        // Only id + name of ONE offering's students is read (a class, not the whole table). The sort "surname, then first name" cannot be
        // written in SQL (the schema has one full_name column), so the list is ordered here and then cut into the requested page.
        var everyone = await (
                from e in db.Enrolments.AsNoTracking()
                join u in db.Users.IgnoreQueryFilters().AsNoTracking() on e.StudentId equals u.Id
                where e.OfferingId == offeringId && (e.Status == EnrolmentStatus.Active || e.Status == EnrolmentStatus.Completed)
                select new GradebookStudent(e.StudentId, u.FullName))
            .ToListAsync(cancellationToken);

        var pageStudents = everyone
            .OrderBy(s => SurnameOf(s.DisplayName), StringComparer.InvariantCultureIgnoreCase)
            .ThenBy(s => FirstNamesOf(s.DisplayName), StringComparer.InvariantCultureIgnoreCase)
            .ThenBy(s => s.StudentId)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToList();
        var total = everyone.Count;

        var marks = new List<GradebookSubmissionMark>();
        if (pageStudents.Count > 0 && assignments.Count > 0)
        {
            var studentIds = pageStudents.Select(s => s.StudentId).ToList();
            var assignmentIds = assignments.Select(a => a.Id).ToList();

            // One query for the whole page: the latest attempt of each (student, assignment) with its grade, if visible.
            marks = await (
                    from s in db.Submissions.AsNoTracking()
                    where studentIds.Contains(s.StudentId) && assignmentIds.Contains(s.AssignmentId)
                          && s.AttemptNo == db.Submissions
                              .Where(other => other.AssignmentId == s.AssignmentId && other.StudentId == s.StudentId)
                              .Max(other => other.AttemptNo)
                    join g in db.Grades.AsNoTracking().Where(g => includeDrafts || g.Status == GradeStatus.Published)
                        on s.Id equals g.SubmissionId into grades
                    from g in grades.DefaultIfEmpty()
                    select new GradebookSubmissionMark(s.AssignmentId, s.StudentId, s.AttemptNo, (GradeStatus?)g.Status, (decimal?)g.Mark))
                .ToListAsync(cancellationToken);
        }

        return new GradebookData(
            passingGrade.Value, assignments, new PagedResult<GradebookStudent>(pageStudents, page, pageSize, total), marks);
    }

    // The surname is the last word of the full name; everything before it is the first name(s). One word = surname only.
    private static string SurnameOf(string fullName)
    {
        var trimmed = fullName.Trim();
        var cut = trimmed.LastIndexOf(' ');
        return cut < 0 ? trimmed : trimmed[(cut + 1)..];
    }

    private static string FirstNamesOf(string fullName)
    {
        var trimmed = fullName.Trim();
        var cut = trimmed.LastIndexOf(' ');
        return cut < 0 ? string.Empty : trimmed[..cut].Trim();
    }
}
