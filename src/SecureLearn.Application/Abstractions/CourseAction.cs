namespace SecureLearn.Application.Abstractions;

/// <summary>
/// Things a person can do inside ONE course offering. The role x action table (the privilege matrix of BACKEND_RULES.md
/// section 8) lives in <c>CourseAccessService</c>; this list only names the actions.
/// </summary>
public enum CourseAction
{
    ViewContent,
    UploadMaterial,
    CreateAssignment,
    SubmitWork,
    ViewSubmissions,
    AssignGrade,
    PublishGrade,
    EditGrade,
    AssignStaff,
    ManageAnnouncements,
    ViewGradebook
}
