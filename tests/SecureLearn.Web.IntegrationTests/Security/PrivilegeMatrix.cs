using SecureLearn.Domain.Constants;

namespace SecureLearn.Web.IntegrationTests.Security;

/// <summary>What body a matrix request carries. Unsafe methods always carry a valid CSRF token as well.</summary>
internal enum MatrixBody
{
    /// <summary>No body (GET, DELETE).</summary>
    None,

    /// <summary>The smallest JSON body, <c>{}</c>: a role that passes authorization gets a 400 (validation) or a business 404/409.</summary>
    Json,

    /// <summary>A multipart form with no parts (the upload routes answer 400 to it once authorization passed).</summary>
    Multipart,
}

/// <summary>
/// One route of <c>docs/endpoints.md</c>. <see cref="InScope"/> and <see cref="OutOfScope"/> are seven letters, one per
/// role in the order of <see cref="PrivilegeMatrix.Roles"/> (Anonymous, Student, TA, Lecturer, CourseDirector, StudentsAdmin,
/// SystemAdmin):
/// <c>U</c> = 401 (no session), <c>F</c> = 403, <c>N</c> = 404 (not linked to the offering), <c>A</c> = authorization passed
/// (2xx, a validation 400, a business 404/409; never 401/403/429/5xx and no <c>access.denied</c> audit row).
/// <see cref="OutOfScope"/> is only for routes with an offering id: the same route on an offering nobody in the test is linked to.
/// </summary>
/// <param name="Method">HTTP method.</param>
/// <param name="Template">Route with <c>{o}</c> (the offering), <c>{x}</c> (an id that does not exist), <c>{adminRole}</c> (CourseDirector) and <c>{staffRole}</c> (TA); written by hand, not read from the app.</param>
/// <param name="Body">Minimal body.</param>
/// <param name="InScope">Expected answers on the offering the staff / student / director ARE linked to.</param>
/// <param name="OutOfScope">Expected answers on an offering they are NOT linked to (null when the route has no scope).</param>
/// <param name="Controller">False for a route that is not a controller action (<c>/healthz</c>).</param>
/// <param name="EndsSession">True when the request ends the caller's session (login, logout): it is sent from a fresh login.</param>
internal sealed record MatrixRow(
    string Method,
    string Template,
    MatrixBody Body,
    string InScope,
    string? OutOfScope = null,
    bool Controller = true,
    bool EndsSession = false)
{
    public override string ToString() => $"{Method} {Template}";
}

/// <summary>
/// THE privilege matrix of the API, written by hand from <c>BACKEND_RULES.md</c> sections 8 and 9 and <c>docs/endpoints.md</c>:
/// every route, every role, in scope and out of scope. <see cref="MatrixRunner"/> sends every cell against a real world and
/// <c>RouteCoverageGuardTests</c> fails when a controller action exists that is not listed here, so a new route cannot skip
/// the matrix: add its row (and its expected letters) in the same change as the route.
/// Rules behind the letters: no session = U; a wrong role (coarse policy) = F even for an offering you are not linked to (D57);
/// right role but not linked = N; linked but the action is not allowed for the role = F; Students Admin and System Admin = F
/// on every course route, linked or not (D36); the Students Admin routes only check that the offering exists.
/// </summary>
internal static class PrivilegeMatrix
{
    public const string Anonymous = "Anonymous";

    /// <summary>The column order of every expectation string.</summary>
    public static readonly string[] Roles =
    [
        Anonymous,
        RoleNames.Student,
        RoleNames.TA,
        RoleNames.Lecturer,
        RoleNames.CourseDirector,
        RoleNames.StudentsAdmin,
        RoleNames.SystemAdmin,
    ];

    private const string Get = "GET";
    private const string Post = "POST";
    private const string Put = "PUT";
    private const string Patch = "PATCH";
    private const string Delete = "DELETE";

    // The five shapes every offering route follows (anonymous, Student, TA, Lecturer, CD, SA, SysAdmin).
    private const string ViewContentIn = "UAAAFFF";
    private const string ViewContentOut = "UNNNNFF";
    private const string StaffOnlyIn = "UFAAFFF";   // CourseStaff policy + a staff CourseAction
    private const string StaffOnlyOut = "UFNNFFF";
    private const string DirectorOnlyIn = "UFFFAFF"; // CourseDirector policy + a director CourseAction
    private const string DirectorOnlyOut = "UFFFNFF";
    private const string LecturerOnlyIn = "UFFAFFF";
    private const string LecturerOnlyOut = "UFFNFFF";
    private const string SystemAdminOnly = "UFFFFFA";
    private const string StudentsAdminOnly = "UFFFFAF";
    private const string SignedIn = "UAAAAAA";

    /// <summary>
    /// The rows. Order matters in one place only: rows that end the session are sent from a fresh login, so the shared
    /// logins live for the whole run.
    /// </summary>
    public static readonly MatrixRow[] Rows =
    [
        // ---- public ----
        new(Get, "/healthz", MatrixBody.None, "AAAAAAA", Controller: false),
        new(Get, "/api/auth/csrf", MatrixBody.None, "AAAAAAA"),
        new(Post, "/api/auth/login", MatrixBody.Json, "AAAAAAA", EndsSession: true),
        new(Post, "/api/auth/logout", MatrixBody.Json, SignedIn, EndsSession: true),

        // ---- any signed-in user ----
        new(Get, "/api/me", MatrixBody.None, SignedIn),
        new(Post, "/api/me/password", MatrixBody.Json, SignedIn),
        new(Get, "/api/me/sessions", MatrixBody.None, SignedIn),
        new(Delete, "/api/me/sessions/{x}", MatrixBody.None, SignedIn),
        new(Get, "/api/announcements/global", MatrixBody.None, SignedIn),

        // ---- System Admin ----
        new(Post, "/api/announcements/global", MatrixBody.Json, SystemAdminOnly),
        new(Delete, "/api/announcements/global/{x}", MatrixBody.None, SystemAdminOnly),
        new(Get, "/api/admin/users", MatrixBody.None, SystemAdminOnly),
        new(Post, "/api/admin/users", MatrixBody.Json, SystemAdminOnly),
        new(Patch, "/api/admin/users/{x}", MatrixBody.Json, SystemAdminOnly),
        new(Delete, "/api/admin/users/{x}", MatrixBody.None, SystemAdminOnly),
        new(Post, "/api/admin/users/{x}/roles", MatrixBody.Json, SystemAdminOnly),
        new(Delete, "/api/admin/users/{x}/roles/{adminRole}", MatrixBody.None, SystemAdminOnly),
        new(Post, "/api/admin/users/{x}/temporary-password", MatrixBody.Json, SystemAdminOnly),
        new(Post, "/api/admin/users/{x}/sessions/revoke", MatrixBody.Json, SystemAdminOnly),
        new(Get, "/api/admin/security/incidents", MatrixBody.None, SystemAdminOnly),
        new(Get, "/api/admin/security/login-attempts", MatrixBody.None, SystemAdminOnly),
        new(Get, "/api/admin/security/audit-logs", MatrixBody.None, SystemAdminOnly),
        new(Get, "/api/admin/reports/access", MatrixBody.None, SystemAdminOnly),
        new(Get, "/api/admin/reports/access.csv", MatrixBody.None, SystemAdminOnly),

        // ---- Course Director (no offering id in the route: the use case filters to the caller's own) ----
        new(Post, "/api/courses", MatrixBody.Json, "UFFFAFF"),
        new(Post, "/api/courses/{x}/offerings", MatrixBody.Json, "UFFFAFF"),
        new(Get, "/api/director/offerings", MatrixBody.None, "UFFFAFF"),
        new(Get, "/api/staff-directory", MatrixBody.None, "UFFFAFF"),
        new(Get, "/api/director/offerings/{o}/assignments", MatrixBody.None, "UFFFAFF", "UFFFNFF"), // CD only, scope ViewSubmissions; a CD not linked = 404 (D98)
        new(Patch, "/api/director/offerings/{o}/passing-grade", MatrixBody.Json, DirectorOnlyIn, DirectorOnlyOut), // CD of THIS offering only (scope AssignStaff)
        new(Get, "/api/departments", MatrixBody.None, "UFFFAFA"), // CourseDirector or SystemAdmin

        // ---- the caller's own offerings, submissions and grades ----
        new(Get, "/api/staff/offerings", MatrixBody.None, "UFAAFFF"),
        new(Get, "/api/student/offerings", MatrixBody.None, "UAFFFFF"),
        new(Get, "/api/student/grades", MatrixBody.None, "UAFFFFF"),
        new(Get, "/api/student/submissions", MatrixBody.None, "UAFFFFF"),
        new(Get, "/api/student/submissions/{x}/download", MatrixBody.None, "UAFFFFF"),

        // ---- Students Admin (no course content; the offering id is only checked to exist) ----
        new(Get, "/api/students-admin/offerings", MatrixBody.None, StudentsAdminOnly),
        new(Get, "/api/students-admin/students", MatrixBody.None, StudentsAdminOnly),
        new(Get, "/api/students-admin/students/accounts", MatrixBody.None, StudentsAdminOnly),
        new(Post, "/api/students-admin/students/accounts", MatrixBody.Json, StudentsAdminOnly),
        new(Patch, "/api/students-admin/students/accounts/{x}", MatrixBody.Json, StudentsAdminOnly),
        new(Post, "/api/students-admin/students/accounts/{x}/temporary-password", MatrixBody.Json, StudentsAdminOnly),
        new(Post, "/api/students-admin/students/accounts/{x}/sessions/revoke", MatrixBody.Json, StudentsAdminOnly),
        new(Get, "/api/students-admin/offerings/{o}/enrolments", MatrixBody.None, StudentsAdminOnly),
        new(Post, "/api/students-admin/offerings/{o}/enrolments", MatrixBody.Json, StudentsAdminOnly),
        new(Patch, "/api/students-admin/enrolments/{x}", MatrixBody.Json, StudentsAdminOnly),

        // ---- course content: View content (Student, TA, Lecturer) ----
        new(Get, "/api/offerings/{o}/materials", MatrixBody.None, ViewContentIn, ViewContentOut),
        new(Get, "/api/offerings/{o}/materials/{x}/download", MatrixBody.None, ViewContentIn, ViewContentOut),
        new(Get, "/api/offerings/{o}/assignments", MatrixBody.None, ViewContentIn, ViewContentOut),
        new(Get, "/api/offerings/{o}/announcements", MatrixBody.None, ViewContentIn, ViewContentOut),

        // ---- course content: staff (TA, Lecturer) ----
        new(Post, "/api/offerings/{o}/materials", MatrixBody.Multipart, StaffOnlyIn, StaffOnlyOut),
        new(Delete, "/api/offerings/{o}/materials/{x}", MatrixBody.None, StaffOnlyIn, StaffOnlyOut),
        new(Patch, "/api/offerings/{o}/materials/{x}/visibility", MatrixBody.Json, StaffOnlyIn, StaffOnlyOut), // hide / show: TA, Lecturer (a CD gets 403)
        new(Post, "/api/offerings/{o}/assignments", MatrixBody.Json, StaffOnlyIn, StaffOnlyOut),
        new(Put, "/api/offerings/{o}/assignments/{x}", MatrixBody.Json, StaffOnlyIn, StaffOnlyOut),
        new(Post, "/api/offerings/{o}/announcements", MatrixBody.Json, StaffOnlyIn, StaffOnlyOut),
        new(Delete, "/api/offerings/{o}/announcements/{x}", MatrixBody.None, StaffOnlyIn, StaffOnlyOut),

        // ---- submissions and grades ----
        new(Post, "/api/offerings/{o}/assignments/{x}/submissions", MatrixBody.Multipart, "UAFFFFF", "UNFFFFF"), // Student only
        new(Get, "/api/offerings/{o}/assignments/{x}/submissions", MatrixBody.None, "UFAAAFF", "UNNNNFF"),       // TA, Lecturer, CD (ViewSubmissions)
        new(Get, "/api/offerings/{o}/submissions/{x}/download", MatrixBody.None, "UFAAAFF", "UNNNNFF"),
        new(Put, "/api/offerings/{o}/submissions/{x}/grade", MatrixBody.Json, StaffOnlyIn, StaffOnlyOut),        // draft: TA, Lecturer
        new(Patch, "/api/offerings/{o}/submissions/{x}/grade", MatrixBody.Json, DirectorOnlyIn, DirectorOnlyOut), // edit: CD only
        new(Post, "/api/offerings/{o}/assignments/{x}/grades/publish", MatrixBody.Json, LecturerOnlyIn, LecturerOnlyOut),
        new(Get, "/api/offerings/{o}/gradebook", MatrixBody.None, "UFAAAFF", "UFNNNFF"), // TA, Lecturer, CD (GradebookReader + ViewGradebook); a student is 403 even out of scope (coarse policy)

        // ---- staffing (Course Director of the offering) ----
        new(Get, "/api/offerings/{o}/staff", MatrixBody.None, DirectorOnlyIn, DirectorOnlyOut),
        new(Post, "/api/offerings/{o}/staff", MatrixBody.Json, DirectorOnlyIn, DirectorOnlyOut),
        new(Delete, "/api/offerings/{o}/staff/{x}/{staffRole}", MatrixBody.None, DirectorOnlyIn, DirectorOnlyOut),
    ];

    /// <summary>How many requests one full pass sends (every row, every role, in scope and out of scope).</summary>
    public static int ExpectedChecks => Rows.Sum(row => (row.OutOfScope is null ? 1 : 2) * Roles.Length);
}
