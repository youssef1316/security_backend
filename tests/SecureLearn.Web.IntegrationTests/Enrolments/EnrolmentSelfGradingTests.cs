using System.Net;
using Microsoft.EntityFrameworkCore;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Enums;
using SecureLearn.Web.IntegrationTests.Auth;
using SecureLearn.Web.IntegrationTests.Database;

namespace SecureLearn.Web.IntegrationTests.Enrolments;

/// <summary>D44 (no self-grading) seen from the enrolment side, both orders, plus the concurrency race (D59).</summary>
[Collection(DatabaseTestGroup.Name)]
public sealed class EnrolmentSelfGradingTests(TestDatabaseFixture database) : EnrolmentTestBase(database)
{
    // A person who may be both staff (global marker) and student (global marker): the only way the conflict can arise.
    private Task<Guid> NewDualAsync(string email, string marker) =>
        TestAccounts.CreateAsync(Factory, email, TestAccounts.StrongPassword, "Dual Person", true, RoleNames.Student, marker);

    // ---------- staff first, then enrol ----------

    [DbTheory]
    [InlineData(RoleNames.TA)]
    [InlineData(RoleNames.Lecturer)]
    public async Task Enrolling_someone_who_is_ta_or_lecturer_on_that_offering_is_409_and_stores_nothing(string role)
    {
        var personId = await NewDualAsync("dual@example.edu", role);
        await AssignStaffOkAsync(personId, role);

        using var response = await EnrolHttpAsync(personId);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeAsync(response)).ShouldBe("enrolment.self_grading");
        (await EnrolmentCountAsync()).ShouldBe(0);
        (await AuditCountAsync(AuditActions.StudentAssign)).ShouldBe(0);
    }

    [DbFact]
    public async Task Enrolling_the_course_director_of_that_offering_is_409()
    {
        // A director who also holds the Student marker (an odd account, but the rule must hold for it).
        var (directorWhoStudies, directorId) = await NewUserLoggedInAsync("director.two@example.edu", RoleNames.CourseDirector, RoleNames.Student);
        using var client = directorWhoStudies;
        await SetDepartmentAsync(directorId, DepartmentId); // new courses take the director's profile department
        var offering = await CreateOfferingAsync(client, await CreateCourseAsync(client, "CS202"));

        using var own = await EnrolHttpAsync(directorId, offering);
        using var other = await EnrolHttpAsync(directorId, OfferingId); // directs a different offering: allowed

        own.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeAsync(own)).ShouldBe("enrolment.self_grading");
        other.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [DbFact]
    public async Task Staff_on_another_offering_and_staff_whose_assignment_ended_may_be_enrolled()
    {
        var elsewhere = await NewDualAsync("elsewhere@example.edu", RoleNames.TA);
        var ended = await NewDualAsync("ended@example.edu", RoleNames.Lecturer);
        var otherOffering = await CreateOfferingAsync(Director, await CreateCourseAsync(Director, "CS202"));
        await AssignStaffOkAsync(elsewhere, "TA", otherOffering);
        await AssignStaffOkAsync(ended, "Lecturer");
        Factory.Clock.Advance(TimeSpan.FromSeconds(5)); // the revoke instant must be after the assignment instant
        (await Director.DeleteAsync($"/api/offerings/{OfferingId}/staff/{ended}/Lecturer")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var first = await EnrolHttpAsync(elsewhere);
        using var second = await EnrolHttpAsync(ended);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    // ---------- enrol first, then staff ----------

    [DbTheory]
    [InlineData(EnrolmentStatus.Active)]
    [InlineData(EnrolmentStatus.Completed)]
    public async Task Staffing_someone_who_is_enrolled_through_this_api_is_409_with_the_staff_code(EnrolmentStatus status)
    {
        var personId = await NewDualAsync("dual@example.edu", RoleNames.TA);
        var enrolmentId = await EnrolOkAsync(personId);
        if (status == EnrolmentStatus.Completed)
        {
            (await PatchStatusAsync(enrolmentId, "completed")).EnsureSuccessStatusCode();
        }

        using var response = await Director.PostAsync($"/api/offerings/{OfferingId}/staff", new { userId = personId, role = "TA" });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeAsync(response)).ShouldBe("staff.self_grading");
        (await QueryAsync(db => db.UserRoles.CountAsync(r => r.UserId == personId && r.ScopeType == ScopeType.Course))).ShouldBe(0);
    }

    [DbFact]
    public async Task A_withdrawn_student_may_be_staffed_but_then_cannot_be_re_activated_until_the_staff_role_ends()
    {
        var personId = await NewDualAsync("dual@example.edu", RoleNames.TA);
        var enrolmentId = await EnrolOkAsync(personId);
        (await PatchStatusAsync(enrolmentId, "withdrawn")).EnsureSuccessStatusCode();
        await AssignStaffOkAsync(personId, "TA"); // allowed: a withdrawn enrolment does not count (D44)

        using var blocked = await PatchStatusAsync(enrolmentId, "active");

        blocked.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await CodeAsync(blocked)).ShouldBe("enrolment.self_grading");
        (await EnrolmentRowAsync(enrolmentId)).Status.ShouldBe(EnrolmentStatus.Withdrawn);
        (await AuditCountAsync(AuditActions.EnrolmentUpdate)).ShouldBe(1); // only the withdrawal

        Factory.Clock.Advance(TimeSpan.FromSeconds(5));
        (await Director.DeleteAsync($"/api/offerings/{OfferingId}/staff/{personId}/TA")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var allowed = await PatchStatusAsync(enrolmentId, "active");
        allowed.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await EnrolmentRowAsync(enrolmentId)).Status.ShouldBe(EnrolmentStatus.Active);
    }

    [DbFact]
    public async Task Withdrawing_or_completing_is_never_blocked_by_a_staff_role()
    {
        // Only a re-activation is an enrolment again. (A staff row cannot exist next to a live enrolment through the API, so it is seeded.)
        var personId = await NewDualAsync("dual@example.edu", RoleNames.TA);
        await EnrolAsync(personId, OfferingId);
        var enrolmentId = await OnlyEnrolmentIdAsync();
        await QueryAsync(async db =>
        {
            var roleId = await db.Roles.Where(r => r.Name == RoleNames.TA).Select(r => r.Id).SingleAsync();
            db.UserRoles.Add(SecureLearn.Domain.Entities.UserRole.ForOffering(personId, roleId, OfferingId, DirectorId, Factory.Clock.UtcNow.AddDays(-1), null));
            await db.SaveChangesAsync();
            return 0;
        });

        (await PatchStatusAsync(enrolmentId, "withdrawn")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    // ---------- the race (D59) ----------

    [DbFact]
    public async Task Assigning_staff_and_enrolling_the_same_person_at_the_same_time_never_both_succeed()
    {
        // The advisory lock makes the two use cases take turns, so the second one's D44 check sees the first one's commit.
        // Several people, one after another, to give an unlucky interleaving more than one chance to appear.
        const int rounds = 8;
        using var director = NewClient();
        (await director.LoginAsync(DirectorEmail, TestAccounts.StrongPassword)).EnsureSuccessStatusCode();

        var staffWins = 0;
        var enrolWins = 0;
        for (var i = 0; i < rounds; i++)
        {
            var personId = await TestAccounts.CreateAsync(
                Factory, $"race{i}@example.edu", null, "Race Person", true, RoleNames.Student, RoleNames.TA);

            var staff = director.PostAsync($"/api/offerings/{OfferingId}/staff", new { userId = personId, role = "TA" });
            var enrol = EnrolHttpAsync(personId);
            var responses = await Task.WhenAll(staff, enrol);
            using var staffResponse = responses[0];
            using var enrolResponse = responses[1];

            var staffOk = staffResponse.StatusCode == HttpStatusCode.Created;
            var enrolOk = enrolResponse.StatusCode == HttpStatusCode.Created;
            (staffOk ^ enrolOk).ShouldBeTrue($"round {i}: staff {staffResponse.StatusCode}, enrol {enrolResponse.StatusCode}");
            (staffOk ? enrolResponse : staffResponse).StatusCode.ShouldBe(HttpStatusCode.Conflict, $"round {i}");

            var staffRows = await QueryAsync(db => db.UserRoles.CountAsync(r => r.UserId == personId && r.ScopeType == ScopeType.Course));
            var enrolments = await QueryAsync(db => db.Enrolments.CountAsync(e => e.StudentId == personId && e.Status != EnrolmentStatus.Withdrawn));
            (staffRows + enrolments).ShouldBe(1, $"round {i}: staff rows {staffRows}, live enrolments {enrolments}");

            if (staffOk)
            {
                staffWins++;
            }
            else
            {
                enrolWins++;
            }
        }

        (staffWins + enrolWins).ShouldBe(rounds);
    }
}
