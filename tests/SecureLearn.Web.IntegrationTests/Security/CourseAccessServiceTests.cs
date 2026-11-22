using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Enums;
using SecureLearn.Infrastructure.Persistence;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Security;

/// <summary>
/// Real Postgres (the shared fixture), not an in-memory fake: the answer depends on query details (validity window
/// comparisons, soft-delete filters, the composite role key) that an in-memory provider would not reproduce faithfully.
/// Each test builds a tiny university (<see cref="CourseWorld"/>) and asks the real <c>CourseAccessService</c>.
/// </summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class CourseAccessServiceTests(TestDatabaseFixture database) : AuthTestBase(database)
{
    private static readonly CourseAction[] All = ExpectedMatrix.AllActions;

    private CourseWorld _world = null!;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _world = await CourseWorld.CreateAsync(Factory);
    }

    private async Task<CourseAccessDecision> CheckAsync(Guid userId, Guid offeringId, CourseAction action)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICourseAccessService>()
            .CheckAsync(userId, offeringId, action, CancellationToken.None);
    }

    private async Task AssertAllActionsAsync(Guid userId, Guid offeringId, Func<CourseAction, CourseAccessDecision> expected, string label)
    {
        foreach (var action in All)
        {
            (await CheckAsync(userId, offeringId, action)).ShouldBe(expected(action), $"{label} x {action}");
        }
    }

    private Task AssertAllAsync(Guid userId, Guid offeringId, CourseAccessDecision expected, string label) =>
        AssertAllActionsAsync(userId, offeringId, _ => expected, label);

    // Links a user to offering A in the given role the way the real data will look.
    private async Task<Guid> LinkedUserAsync(string role)
    {
        var id = await _world.NewUserAsync($"{role.ToLowerInvariant()}@example.edu");
        switch (role)
        {
            case RoleNames.Student:
                await _world.GrantGlobalAsync(id, RoleNames.Student);
                await _world.EnrolAsync(id, _world.OfferingA);
                break;
            case RoleNames.CourseDirector:
                // The seeded director of A already holds both halves of the link.
                return _world.DirectorA;
            default:
                await _world.GrantCourseAsync(id, role, _world.OfferingA);
                break;
        }

        return id;
    }

    // ---------- every cell of the matrix: linked, then not linked ----------

    [DbTheory]
    [InlineData(RoleNames.Student)]
    [InlineData(RoleNames.TA)]
    [InlineData(RoleNames.Lecturer)]
    [InlineData(RoleNames.CourseDirector)]
    public async Task A_linked_user_gets_exactly_the_documented_answer_for_every_action(string role)
    {
        var user = await LinkedUserAsync(role);

        await AssertAllActionsAsync(user, _world.OfferingA, action => ExpectedMatrix.ForLinkedRole(role, action), $"{role} on own offering");
    }

    [DbTheory]
    [InlineData(RoleNames.Student)]
    [InlineData(RoleNames.TA)]
    [InlineData(RoleNames.Lecturer)]
    [InlineData(RoleNames.CourseDirector)]
    public async Task The_same_user_on_an_offering_they_are_not_linked_to_is_not_linked_for_every_action(string role)
    {
        var user = await LinkedUserAsync(role);

        await AssertAllAsync(user, _world.OfferingB, CourseAccessDecision.NotLinked, $"{role} on the other offering");
    }

    [DbTheory]
    [InlineData(RoleNames.StudentsAdmin)]
    [InlineData(RoleNames.SystemAdmin)]
    public async Task System_roles_never_get_academic_access_on_any_offering_even_one_that_does_not_exist(string role)
    {
        var admin = await _world.NewUserAsync("admin@example.edu");
        await _world.GrantGlobalAsync(admin, role);

        await AssertAllAsync(admin, _world.OfferingA, CourseAccessDecision.Forbidden, $"{role} on A");
        await AssertAllAsync(admin, _world.OfferingB, CourseAccessDecision.Forbidden, $"{role} on B");
        await AssertAllAsync(admin, Guid.NewGuid(), CourseAccessDecision.Forbidden, $"{role} on a missing offering");
    }

    // ---------- validity windows ----------

    [DbFact]
    public async Task An_expired_ta_assignment_is_not_linked()
    {
        var ta = await _world.NewUserAsync("ta@example.edu");
        await _world.GrantCourseAsync(ta, RoleNames.TA, _world.OfferingA, TimeSpan.FromDays(-30), TimeSpan.FromDays(-1));

        await AssertAllAsync(ta, _world.OfferingA, CourseAccessDecision.NotLinked, "expired TA");
    }

    [DbFact]
    public async Task A_not_yet_valid_ta_assignment_is_not_linked_until_it_starts()
    {
        var ta = await _world.NewUserAsync("ta@example.edu");
        await _world.GrantCourseAsync(ta, RoleNames.TA, _world.OfferingA, TimeSpan.FromHours(2));

        await AssertAllAsync(ta, _world.OfferingA, CourseAccessDecision.NotLinked, "future TA");

        Factory.Clock.Advance(TimeSpan.FromHours(3));
        (await CheckAsync(ta, _world.OfferingA, CourseAction.AssignGrade)).ShouldBe(CourseAccessDecision.Allowed);
    }

    [DbFact]
    public async Task A_revoked_ta_loses_access_at_once()
    {
        var ta = await _world.NewUserAsync("ta@example.edu");
        await _world.GrantCourseAsync(ta, RoleNames.TA, _world.OfferingA);
        (await CheckAsync(ta, _world.OfferingA, CourseAction.AssignGrade)).ShouldBe(CourseAccessDecision.Allowed);

        Factory.Clock.Advance(TimeSpan.FromMinutes(5));
        await _world.RevokeCourseRoleAsync(ta, RoleNames.TA, _world.OfferingA);
        Factory.Clock.Advance(TimeSpan.FromSeconds(1));

        await AssertAllAsync(ta, _world.OfferingA, CourseAccessDecision.NotLinked, "revoked TA");
    }

    [DbFact]
    public async Task The_window_is_closed_at_the_start_and_open_at_the_end()
    {
        var starts = await _world.NewUserAsync("starts@example.edu");
        var ends = await _world.NewUserAsync("ends@example.edu");
        await _world.GrantCourseAsync(starts, RoleNames.TA, _world.OfferingA, validFromOffset: TimeSpan.Zero);
        await _world.GrantCourseAsync(ends, RoleNames.TA, _world.OfferingA, validUntilOffset: TimeSpan.Zero);

        // valid_from <= now: a window that starts exactly now is valid. valid_until > now: one that ends exactly now is not.
        (await CheckAsync(starts, _world.OfferingA, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.Allowed);
        (await CheckAsync(ends, _world.OfferingA, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.NotLinked);
    }

    [DbFact]
    public async Task A_ta_assignment_that_ends_in_the_future_stops_working_when_the_clock_passes_it()
    {
        var ta = await _world.NewUserAsync("ta@example.edu");
        await _world.GrantCourseAsync(ta, RoleNames.TA, _world.OfferingA, validUntilOffset: TimeSpan.FromMinutes(10));
        (await CheckAsync(ta, _world.OfferingA, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.Allowed);

        Factory.Clock.Advance(TimeSpan.FromMinutes(11));

        (await CheckAsync(ta, _world.OfferingA, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.NotLinked);
    }

    [DbFact]
    public async Task An_expired_course_director_row_is_not_linked_even_though_the_offering_names_them()
    {
        var cd = await _world.NewUserAsync("cd@example.edu");
        await _world.GrantCourseAsync(cd, RoleNames.CourseDirector, _world.OfferingA, TimeSpan.FromDays(-30), TimeSpan.FromDays(-1));
        await ChangeDirectorAsync(_world.OfferingA, cd);

        await AssertAllAsync(cd, _world.OfferingA, CourseAccessDecision.NotLinked, "CD with expired row");
    }

    // ---------- accounts and offerings that are switched off ----------

    [DbFact]
    public async Task An_inactive_user_is_not_linked_even_with_a_valid_role()
    {
        var ta = await _world.NewUserAsync("ta@example.edu");
        await _world.GrantCourseAsync(ta, RoleNames.TA, _world.OfferingA);
        await _world.DeactivateUserAsync(ta);

        await AssertAllAsync(ta, _world.OfferingA, CourseAccessDecision.NotLinked, "inactive TA");
    }

    [DbFact]
    public async Task A_soft_deleted_user_is_not_linked()
    {
        var ta = await _world.NewUserAsync("ta@example.edu");
        await _world.GrantCourseAsync(ta, RoleNames.TA, _world.OfferingA);
        await _world.SoftDeleteUserAsync(ta);

        await AssertAllAsync(ta, _world.OfferingA, CourseAccessDecision.NotLinked, "deleted TA");
    }

    [DbFact]
    public async Task An_inactive_system_admin_gets_no_answer_that_reveals_anything()
    {
        var admin = await _world.NewUserAsync("admin@example.edu");
        await _world.GrantGlobalAsync(admin, RoleNames.SystemAdmin);
        await _world.DeactivateUserAsync(admin);

        await AssertAllAsync(admin, _world.OfferingA, CourseAccessDecision.NotLinked, "inactive SysAdmin");
    }

    // The offerings table has no is_active column (nothing was invented). An offering is "switched off" by
    // soft-deleting its course, and then nobody is linked to it any more.
    [DbFact]
    public async Task An_offering_of_a_soft_deleted_course_is_not_linked_for_anyone()
    {
        var ta = await _world.NewUserAsync("ta@example.edu");
        await _world.GrantCourseAsync(ta, RoleNames.TA, _world.OfferingA);
        await _world.SoftDeleteCourseAsync(_world.CourseA);

        await AssertAllAsync(ta, _world.OfferingA, CourseAccessDecision.NotLinked, "TA on deleted course");
        await AssertAllAsync(_world.DirectorA, _world.OfferingA, CourseAccessDecision.NotLinked, "CD on deleted course");
    }

    [DbFact]
    public async Task An_unknown_user_or_unknown_offering_is_not_linked()
    {
        var ta = await _world.NewUserAsync("ta@example.edu");
        await _world.GrantCourseAsync(ta, RoleNames.TA, _world.OfferingA);

        await AssertAllAsync(Guid.NewGuid(), _world.OfferingA, CourseAccessDecision.NotLinked, "unknown user");
        await AssertAllAsync(ta, Guid.NewGuid(), CourseAccessDecision.NotLinked, "unknown offering");
        await AssertAllAsync(ta, Guid.Empty, CourseAccessDecision.NotLinked, "empty offering id");
    }

    // ---------- course directors ----------

    [DbFact]
    public async Task The_course_director_of_course_A_is_not_linked_to_the_offering_of_course_B()
    {
        await AssertAllAsync(_world.DirectorA, _world.OfferingB, CourseAccessDecision.NotLinked, "CD of A on B");
        await AssertAllAsync(_world.DirectorB, _world.OfferingA, CourseAccessDecision.NotLinked, "CD of B on A");
    }

    [DbFact]
    public async Task A_course_director_row_alone_is_not_enough_the_offering_must_name_the_user()
    {
        var impostor = await _world.NewUserAsync("impostor@example.edu");
        await _world.GrantCourseAsync(impostor, RoleNames.CourseDirector, _world.OfferingA); // row exists, offering names DirectorA

        await AssertAllAsync(impostor, _world.OfferingA, CourseAccessDecision.NotLinked, "CD row without being the offering's director");
    }

    [DbFact]
    public async Task Being_named_as_director_is_not_enough_the_course_director_row_must_exist()
    {
        var named = await _world.NewUserAsync("named@example.edu");
        await ChangeDirectorAsync(_world.OfferingA, named); // offering names them, no user_roles row

        await AssertAllAsync(named, _world.OfferingA, CourseAccessDecision.NotLinked, "named director without a role row");
    }

    // ---------- students ----------

    [DbFact]
    public async Task A_student_whose_enrolment_is_withdrawn_is_not_linked()
    {
        var student = await _world.NewUserAsync("student@example.edu");
        await _world.GrantGlobalAsync(student, RoleNames.Student);
        await _world.EnrolAsync(student, _world.OfferingA, EnrolmentStatus.Withdrawn);

        await AssertAllAsync(student, _world.OfferingA, CourseAccessDecision.NotLinked, "student Withdrawn");
    }

    // D43: a completed student keeps READ-ONLY access: ViewContent is allowed, every other action is 403 (linked).
    [DbFact]
    public async Task A_student_whose_enrolment_is_completed_may_view_content_and_nothing_else()
    {
        var student = await _world.NewUserAsync("student@example.edu");
        await _world.GrantGlobalAsync(student, RoleNames.Student);
        await _world.EnrolAsync(student, _world.OfferingA, EnrolmentStatus.Completed);

        (await CheckAsync(student, _world.OfferingA, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.Allowed);
        await AssertAllActionsAsync(student, _world.OfferingA, ExpectedMatrix.ForCompletedStudent, "completed student");
    }

    [DbFact]
    public async Task A_completed_student_cannot_submit_work()
    {
        var student = await _world.NewUserAsync("student@example.edu");
        await _world.GrantGlobalAsync(student, RoleNames.Student);
        await _world.EnrolAsync(student, _world.OfferingA, EnrolmentStatus.Completed);

        (await CheckAsync(student, _world.OfferingA, CourseAction.SubmitWork)).ShouldBe(CourseAccessDecision.Forbidden);
    }

    [DbFact]
    public async Task A_completed_student_is_not_linked_to_another_offering()
    {
        var student = await _world.NewUserAsync("student@example.edu");
        await _world.GrantGlobalAsync(student, RoleNames.Student);
        await _world.EnrolAsync(student, _world.OfferingA, EnrolmentStatus.Completed);

        await AssertAllAsync(student, _world.OfferingB, CourseAccessDecision.NotLinked, "completed student of A on B");
    }

    [DbFact]
    public async Task A_completed_student_without_a_valid_global_student_role_is_not_linked()
    {
        var student = await _world.NewUserAsync("student@example.edu");
        await _world.EnrolAsync(student, _world.OfferingA, EnrolmentStatus.Completed);

        await AssertAllAsync(student, _world.OfferingA, CourseAccessDecision.NotLinked, "completed, no Student role");
    }

    [DbFact]
    public async Task A_student_enrolled_in_A_is_not_linked_to_B()
    {
        var student = await LinkedUserAsync(RoleNames.Student);

        await AssertAllAsync(student, _world.OfferingB, CourseAccessDecision.NotLinked, "student of A on B");
    }

    [DbFact]
    public async Task A_student_without_the_global_student_role_is_not_linked_even_if_enrolled()
    {
        var student = await _world.NewUserAsync("student@example.edu");
        await _world.EnrolAsync(student, _world.OfferingA);

        await AssertAllAsync(student, _world.OfferingA, CourseAccessDecision.NotLinked, "enrolled, no Student role");
    }

    [DbFact]
    public async Task A_student_whose_global_role_expired_is_not_linked()
    {
        var student = await _world.NewUserAsync("student@example.edu");
        await _world.GrantGlobalAsync(student, RoleNames.Student, TimeSpan.FromDays(-30), TimeSpan.FromDays(-1));
        await _world.EnrolAsync(student, _world.OfferingA);

        await AssertAllAsync(student, _world.OfferingA, CourseAccessDecision.NotLinked, "enrolled, expired Student role");
    }

    [DbFact]
    public async Task A_withdrawn_student_who_is_re_enrolled_gets_access_back()
    {
        var student = await _world.NewUserAsync("student@example.edu");
        await _world.GrantGlobalAsync(student, RoleNames.Student);
        await _world.EnrolAsync(student, _world.OfferingA, EnrolmentStatus.Withdrawn);
        (await CheckAsync(student, _world.OfferingA, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.NotLinked);

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Enrolments.SingleAsync(e => e.StudentId == student);
            row.ChangeStatus(EnrolmentStatus.Active);
            await db.SaveChangesAsync();
        }

        (await CheckAsync(student, _world.OfferingA, CourseAction.ViewContent)).ShouldBe(CourseAccessDecision.Allowed);
    }

    // ---------- global markers and mixed roles ----------

    [DbTheory]
    [InlineData(RoleNames.TA)]
    [InlineData(RoleNames.Lecturer)]
    public async Task A_global_ta_or_lecturer_marker_gives_no_course_access(string role)
    {
        var user = await _world.NewUserAsync("marker@example.edu");
        await _world.GrantGlobalAsync(user, role); // S6 creates these markers; only course-scope rows link a user to an offering

        await AssertAllAsync(user, _world.OfferingA, CourseAccessDecision.NotLinked, $"global {role} marker");
    }

    [DbFact]
    public async Task Roles_on_the_same_offering_add_up_any_linked_role_that_may_do_it_is_enough()
    {
        var user = await _world.NewUserAsync("both@example.edu");
        await _world.GrantCourseAsync(user, RoleNames.TA, _world.OfferingA);
        await _world.GrantGlobalAsync(user, RoleNames.Student);
        await _world.EnrolAsync(user, _world.OfferingA);

        // TA may assign grades, Student may submit: both are Allowed, and PublishGrade (neither) is Forbidden.
        (await CheckAsync(user, _world.OfferingA, CourseAction.AssignGrade)).ShouldBe(CourseAccessDecision.Allowed);
        (await CheckAsync(user, _world.OfferingA, CourseAction.SubmitWork)).ShouldBe(CourseAccessDecision.Allowed);
        (await CheckAsync(user, _world.OfferingA, CourseAction.PublishGrade)).ShouldBe(CourseAccessDecision.Forbidden);
    }

    [DbFact]
    public async Task A_linked_ta_who_is_also_system_admin_gets_the_ta_answer_on_A_and_forbidden_on_B()
    {
        var user = await _world.NewUserAsync("both@example.edu");
        await _world.GrantCourseAsync(user, RoleNames.TA, _world.OfferingA);
        await _world.GrantGlobalAsync(user, RoleNames.SystemAdmin);

        (await CheckAsync(user, _world.OfferingA, CourseAction.UploadMaterial)).ShouldBe(CourseAccessDecision.Allowed);
        (await CheckAsync(user, _world.OfferingA, CourseAction.PublishGrade)).ShouldBe(CourseAccessDecision.Forbidden);
        await AssertAllAsync(user, _world.OfferingB, CourseAccessDecision.Forbidden, "TA of A who is SysAdmin, on B");
    }

    [DbFact]
    public async Task A_ta_of_A_and_a_ta_of_B_are_kept_apart()
    {
        var taA = await _world.NewUserAsync("taa@example.edu");
        var taB = await _world.NewUserAsync("tab@example.edu");
        await _world.GrantCourseAsync(taA, RoleNames.TA, _world.OfferingA);
        await _world.GrantCourseAsync(taB, RoleNames.TA, _world.OfferingB);

        (await CheckAsync(taA, _world.OfferingA, CourseAction.AssignGrade)).ShouldBe(CourseAccessDecision.Allowed);
        (await CheckAsync(taA, _world.OfferingB, CourseAction.AssignGrade)).ShouldBe(CourseAccessDecision.NotLinked);
        (await CheckAsync(taB, _world.OfferingB, CourseAction.AssignGrade)).ShouldBe(CourseAccessDecision.Allowed);
        (await CheckAsync(taB, _world.OfferingA, CourseAction.AssignGrade)).ShouldBe(CourseAccessDecision.NotLinked);
    }

    // ---------- helpers ----------

    private async Task ChangeDirectorAsync(Guid offeringId, Guid newDirector)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var offering = await db.CourseOfferings.SingleAsync(o => o.Id == offeringId);
        offering.ChangeDirector(newDirector);
        await db.SaveChangesAsync();
    }
}
