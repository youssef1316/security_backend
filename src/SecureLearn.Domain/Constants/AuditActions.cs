namespace SecureLearn.Domain.Constants;

/// <summary>Stable action names written to <c>audit_logs.action</c>. Never use string literals for these.</summary>
public static class AuditActions
{
    public const string LoginSucceeded = "login.succeeded";
    public const string LoginFailed = "login.failed";
    public const string Logout = "logout";
    public const string PasswordChange = "password.change";
    public const string AccessDenied = "access.denied";
    public const string UserPasswordReset = "user.password_reset"; // System Admin issued a new temporary password (never the value)
    public const string UserCreate = "user.create";
    public const string UserUpdate = "user.update";           // profile fields edited by a System Admin
    public const string UserDeactivate = "user.deactivate";   // sessions are revoked with it
    public const string UserReactivate = "user.reactivate";
    public const string UserDelete = "user.delete";           // System Admin soft-deleted the account (roles ended, sessions revoked); email and university id stay taken
    public const string RoleAssign = "role.assign";           // CD / SA / SysAdmin by System Admin
    public const string RoleRevoke = "role.revoke";
    public const string CourseCreate = "course.create";
    public const string OfferingCreate = "offering.create";
    public const string OfferingPassingGradeChange = "offering.passing_grade_change"; // Course Director changed the pass mark
    public const string OfferingDirectorChange = "offering.director_change"; // System Admin made someone Course Director: an active offering of their department was handed over
    public const string StaffAssign = "staff.assign";         // TA / Lecturer by Course Director
    public const string StaffRevoke = "staff.revoke";         // the same assignment ended (valid_until = now)
    public const string StudentAssign = "student.assign";     // enrolment by Students Admin
    public const string EnrolmentUpdate = "enrolment.update"; // status change by Students Admin (withdraw / complete / re-activate)
    public const string EnrolmentAutoComplete = "enrolment.auto_complete"; // the system completed the enrolment (semester over, all grades published, total >= passing grade); no acting user
    public const string MaterialUpload = "material.upload";
    public const string MaterialDelete = "material.delete";   // soft delete; the stored file is kept
    public const string MaterialVisibilityChange = "material.visibility_change"; // staff hid / showed a material
    public const string AssignmentUpdate = "assignment.update";
    public const string AnnouncementCreate = "announcement.create";
    public const string AnnouncementDelete = "announcement.delete";
    public const string AssignmentCreate = "assignment.create";
    public const string SubmissionCreate = "submission.create";
    public const string GradeCreate = "grade.create";
    public const string GradeUpdate = "grade.update";
    public const string GradePublish = "grade.publish";
    public const string SessionRevoke = "session.revoke";
    public const string UploadRejected = "upload.rejected";
    public const string ReportView = "report.view";           // a System Admin read a security report (query shape only, never personal filter values)
    public const string ReportExport = "report.export";       // a System Admin downloaded the access report as CSV
}
