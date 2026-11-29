using SecureLearn.Application.Common;

namespace SecureLearn.Application.Features.Gradebook;

/// <summary>The gradebook of one offering: the columns, and one page of student rows.</summary>
public sealed record GradebookDto(
    Guid OfferingId,
    decimal PassingGrade,
    IReadOnlyList<GradebookAssignmentDto> Assignments,
    PagedResult<GradebookStudentDto> Students);
