using SecureLearn.Application.Common;

namespace SecureLearn.Application.Features.Gradebook;

/// <summary>What the gateway hands to the service: the raw facts, with no rule applied yet.</summary>
public sealed record GradebookData(
    decimal PassingGrade,
    IReadOnlyList<GradebookAssignmentDto> Assignments,
    PagedResult<GradebookStudent> Students,
    IReadOnlyList<GradebookSubmissionMark> Marks);
