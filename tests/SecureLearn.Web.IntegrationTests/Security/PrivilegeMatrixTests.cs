using SecureLearn.Domain.Constants;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;
using SecureLearn.Web.IntegrationTests.Enrolments;

namespace SecureLearn.Web.IntegrationTests.Security;

/// <summary>
/// S12: every role (anonymous, Student, TA, Lecturer, Course Director, Students Admin, System Admin) against EVERY route of
/// <c>docs/endpoints.md</c>, on an offering the roles are linked to and on one they are not (see <see cref="PrivilegeMatrix"/>).
/// One shared world and one login per role keep it to a few seconds. The per-section tests still check what the routes DO; this
/// one checks WHO gets through. <c>RouteCoverageGuardTests</c> makes sure no route is missing from the table.
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class PrivilegeMatrixTests(TestDatabaseFixture database) : EnrolmentTestBase(database)
{
    [DbFact]
    public async Task Every_role_gets_the_expected_answer_on_every_route_in_and_out_of_scope()
    {
        var world = await BuildWorldAsync();

        var result = await MatrixRunner.RunAsync(world);

        result.Checks.ShouldBe(PrivilegeMatrix.ExpectedChecks);
        result.Failures.ShouldBeEmpty($"{result.Failures.Count} wrong cell(s):{Environment.NewLine}{string.Join(Environment.NewLine, result.Failures)}");
    }

    // Offering A (OfferingId) comes from the base class: made through the real Course Director API, so the director link
    // exists. Offering B belongs to a second director; nobody else is linked to it.
    private async Task<MatrixWorld> BuildWorldAsync()
    {
        var (otherDirector, _) = await NewDirectorAsync("director.two@example.edu");
        var otherCourse = await CreateCourseAsync(otherDirector, "CS102");
        var offeringB = await CreateOfferingAsync(otherDirector, otherCourse);
        otherDirector.Dispose();

        var (systemAdmin, _) = await NewAdminAsync("system.admin@example.edu");

        var taId = await NewStaffCandidateAsync("ta.one@example.edu", RoleNames.TA);
        await AssignStaffOkAsync(taId, RoleNames.TA, OfferingId);
        var lecturerId = await NewStaffCandidateAsync("lecturer.one@example.edu", RoleNames.Lecturer, "Lee Lecturer");
        await AssignStaffOkAsync(lecturerId, RoleNames.Lecturer, OfferingId);
        var studentId = await NewStudentAsync("student.one@example.edu");
        await EnrolOkAsync(studentId, OfferingId);

        var logins = new Dictionary<string, string>
        {
            [RoleNames.Student] = "student.one@example.edu",
            [RoleNames.TA] = "ta.one@example.edu",
            [RoleNames.Lecturer] = "lecturer.one@example.edu",
            [RoleNames.CourseDirector] = DirectorEmail,
            [RoleNames.StudentsAdmin] = StudentsAdminEmail,
            [RoleNames.SystemAdmin] = "system.admin@example.edu",
        };

        async Task<ApiClient> LoginAsync(string role)
        {
            var client = NewClient();
            (await client.LoginAsync(logins[role], TestAccounts.StrongPassword)).EnsureSuccessStatusCode();
            return client;
        }

        var clients = new Dictionary<string, ApiClient>
        {
            [RoleNames.Student] = await LoginAsync(RoleNames.Student),
            [RoleNames.TA] = await LoginAsync(RoleNames.TA),
            [RoleNames.Lecturer] = await LoginAsync(RoleNames.Lecturer),
            [RoleNames.CourseDirector] = Director,
            [RoleNames.StudentsAdmin] = Sa,
            [RoleNames.SystemAdmin] = systemAdmin,
        };

        var anonymous = NewClient();
        await anonymous.FetchCsrfAsync();

        return new MatrixWorld
        {
            Factory = Factory,
            OfferingIn = OfferingId,
            OfferingOut = offeringB,
            Anonymous = anonymous,
            Clients = clients,
            FreshLoginAsync = LoginAsync,
        };
    }
}
