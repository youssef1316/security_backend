using System.Net;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Tests.Entities;

public sealed class OtherEntityTests
{
    // ---- Course ----
    [Theory]
    [InlineData(0)]
    [InlineData(121)]
    [InlineData(-1)]
    public void Course_credits_must_be_between_1_and_120(short credits)
    {
        var ex = Should.Throw<DomainException>(() =>
            Course.Create(TestData.Id(), null, "CS101", "Intro", credits, null, TestData.Id()));

        ex.Code.ShouldBe("course.credits_out_of_range");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(120)]
    public void Course_credits_boundaries_are_accepted(short credits)
    {
        Course.Create(TestData.Id(), null, "CS101", "Intro", credits, null, TestData.Id()).Credits.ShouldBe(credits);
    }

    [Fact]
    public void Course_code_is_limited_to_twenty_characters()
    {
        Should.Throw<DomainException>(() =>
            Course.Create(TestData.Id(), null, new string('C', 21), "Intro", 10, null, TestData.Id()));
    }

    // ---- UserRole ----
    [Fact]
    public void Global_role_uses_the_empty_guid_as_scope()
    {
        var role = UserRole.Global(TestData.Id(), TestData.Id(), TestData.Id(), TestData.Now);

        role.ScopeType.ShouldBe(ScopeType.Global);
        role.ScopeId.ShouldBe(Guid.Empty);
        role.ValidUntil.ShouldBeNull();
    }

    [Fact]
    public void Offering_role_needs_a_real_offering_id()
    {
        var offering = TestData.Id();

        var role = UserRole.ForOffering(TestData.Id(), TestData.Id(), offering, TestData.Id(), TestData.Now, null);

        role.ScopeType.ShouldBe(ScopeType.Course);
        role.ScopeId.ShouldBe(offering);
        Should.Throw<DomainException>(() =>
            UserRole.ForOffering(TestData.Id(), TestData.Id(), Guid.Empty, TestData.Id(), TestData.Now, null));
    }

    [Fact]
    public void Role_period_must_end_after_it_starts()
    {
        var ex = Should.Throw<DomainException>(() =>
            UserRole.ForOffering(TestData.Id(), TestData.Id(), TestData.Id(), TestData.Id(), TestData.Now, TestData.Now));

        ex.Code.ShouldBe("user_role.invalid_period");
    }

    [Fact]
    public void Revoke_ends_the_role_now_and_is_idempotent()
    {
        var role = UserRole.ForOffering(TestData.Id(), TestData.Id(), TestData.Id(), TestData.Id(), TestData.Now, null);
        var revokedAt = TestData.Now.AddDays(3);

        role.IsValidAt(revokedAt.AddSeconds(-1)).ShouldBeTrue();
        role.Revoke(revokedAt);
        role.Revoke(revokedAt.AddDays(1));

        role.ValidUntil.ShouldBe(revokedAt);
        role.IsValidAt(revokedAt).ShouldBeFalse();
        role.IsValidAt(TestData.Now.AddSeconds(-1)).ShouldBeFalse();
    }

    [Fact]
    public void Revoke_in_the_same_instant_as_the_grant_still_gives_a_valid_period()
    {
        var role = UserRole.ForOffering(TestData.Id(), TestData.Id(), TestData.Id(), TestData.Id(), TestData.Now, null);

        role.Revoke(TestData.Now);

        role.ValidUntil.ShouldNotBeNull();
        role.ValidUntil!.Value.ShouldBeGreaterThan(role.ValidFrom);
    }

    // ---- Role ----
    [Fact]
    public void Only_the_six_fixed_roles_can_be_created()
    {
        Should.Throw<DomainException>(() => Role.Create("Superuser", "no")).Code.ShouldBe("role.unknown");

        Role.Create(RoleNames.Student, "Student").IsPrivileged.ShouldBeFalse();
        Role.Create(RoleNames.TA, "TA").IsPrivileged.ShouldBeFalse();
        Role.Create(RoleNames.SystemAdmin, "Admin").IsPrivileged.ShouldBeTrue();
        Role.Create(RoleNames.Lecturer, "Lecturer").IsPrivileged.ShouldBeTrue();
    }

    // ---- User ----
    [Fact]
    public void User_is_created_active_without_a_password()
    {
        var user = User.Create("  a.b@uni.edu ", " Ada Byron ", "U123", null);

        user.Email.ShouldBe("a.b@uni.edu");
        user.UserName.ShouldBe("a.b@uni.edu");
        user.FullName.ShouldBe("Ada Byron");
        user.IsActive.ShouldBeTrue();
        user.PasswordHash.ShouldBeNull();
        user.Id.ShouldNotBe(Guid.Empty);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no-at-sign")]
    [InlineData("@x.com")]
    [InlineData("a@")]
    public void User_email_must_look_like_an_email(string email)
    {
        var ex = Should.Throw<DomainException>(() => User.Create(email, "Name", null, null));

        ex.Code.ShouldBe("user.email_invalid");
    }

    [Fact]
    public void User_soft_delete_deactivates_and_keeps_the_first_timestamp()
    {
        var user = User.Create("a@uni.edu", "Ada", null, null);

        user.MarkDeleted(TestData.Now);
        user.MarkDeleted(TestData.Now.AddDays(1));

        user.DeletedAt.ShouldBe(TestData.Now);
        user.IsActive.ShouldBeFalse();
        Should.Throw<DomainException>(user.Reactivate).Code.ShouldBe("user.deleted");
    }

    [Fact]
    public void User_can_be_deactivated_and_reactivated()
    {
        var user = User.Create("a@uni.edu", "Ada", null, null);

        user.Deactivate();
        user.IsActive.ShouldBeFalse();
        user.Reactivate();
        user.IsActive.ShouldBeTrue();
    }

    // ---- UserSession ----
    [Fact]
    public void Session_stores_only_a_valid_hash_and_truncates_the_user_agent()
    {
        var session = UserSession.Start(TestData.Id(), TestData.Sha, IPAddress.Loopback,
            new string('u', 2000), TestData.Now, TestData.Now.AddHours(8));

        session.UserAgent!.Length.ShouldBe(UserSession.UserAgentMaxLength);
        Should.Throw<DomainException>(() =>
            UserSession.Start(TestData.Id(), "short", null, null, TestData.Now, TestData.Now.AddHours(1)));
    }

    [Fact]
    public void Session_is_active_until_it_expires_or_is_revoked()
    {
        var session = UserSession.Start(TestData.Id(), TestData.Sha, null, null, TestData.Now, TestData.Now.AddHours(8));

        session.IsActiveAt(TestData.Now.AddHours(7)).ShouldBeTrue();
        session.IsActiveAt(TestData.Now.AddHours(8)).ShouldBeFalse();

        session.Revoke(TestData.Now.AddHours(1));
        session.Revoke(TestData.Now.AddHours(2));
        session.RevokedAt.ShouldBe(TestData.Now.AddHours(1));
        session.IsActiveAt(TestData.Now.AddHours(2)).ShouldBeFalse();
    }

    [Fact]
    public void Session_expiry_must_be_in_the_future()
    {
        var ex = Should.Throw<DomainException>(() =>
            UserSession.Start(TestData.Id(), TestData.Sha, null, null, TestData.Now, TestData.Now));

        ex.Code.ShouldBe("session.invalid_expiry");
    }

    [Fact]
    public void Session_last_seen_never_moves_backwards()
    {
        var session = UserSession.Start(TestData.Id(), TestData.Sha, null, null, TestData.Now, TestData.Now.AddHours(8));

        session.Touch(TestData.Now.AddMinutes(5));
        session.Touch(TestData.Now.AddMinutes(1));

        session.LastSeenAt.ShouldBe(TestData.Now.AddMinutes(5));
    }

    // ---- LoginAttempt ----
    [Fact]
    public void Login_attempt_normalises_and_cuts_hostile_emails_instead_of_rejecting_them()
    {
        var attempt = LoginAttempt.Failure(" Mixed@Case.com ", IPAddress.Loopback, "bad_password", TestData.Now);
        var huge = LoginAttempt.Failure(new string('a', 5000), null, "unknown_user", TestData.Now);

        attempt.NormalizedEmail.ShouldBe("MIXED@CASE.COM");
        attempt.Succeeded.ShouldBeFalse();
        attempt.FailureReason.ShouldBe("bad_password");
        huge.NormalizedEmail.Length.ShouldBe(LoginAttempt.NormalizedEmailMaxLength);
        LoginAttempt.Success("a@b.c", null, TestData.Now).FailureReason.ShouldBeNull();
    }

    // ---- CourseMaterial ----
    [Fact]
    public void Material_is_hidden_until_visible_from_and_after_deletion()
    {
        var visibleFrom = TestData.Now.AddDays(1);
        var material = CourseMaterial.Upload(TestData.Id(), TestData.Id(), "Week 1", "off/key", "application/pdf", 10,
            TestData.Sha, visibleFrom);

        material.IsVisibleAt(TestData.Now).ShouldBeFalse();
        material.IsVisibleAt(visibleFrom).ShouldBeTrue();

        material.MarkDeleted(visibleFrom);
        material.IsVisibleAt(visibleFrom.AddDays(1)).ShouldBeFalse();
    }

    [Fact]
    public void Material_without_visible_from_is_visible_at_once()
    {
        var material = CourseMaterial.Upload(TestData.Id(), TestData.Id(), "Week 1", "off/key", "application/pdf", 10,
            TestData.Sha, null);

        material.IsVisibleAt(TestData.Now).ShouldBeTrue();
    }

    [Fact]
    public void Hidden_material_is_not_visible_to_students_until_shown_again()
    {
        var material = CourseMaterial.Upload(TestData.Id(), TestData.Id(), "Week 1", "off/key", "application/pdf", 10,
            TestData.Sha, null, weekNumber: 1, isHidden: true);

        material.IsHidden.ShouldBeTrue();
        material.IsVisibleAt(TestData.Now).ShouldBeFalse();

        material.Show();
        material.IsHidden.ShouldBeFalse();
        material.IsVisibleAt(TestData.Now).ShouldBeTrue();

        material.Hide();
        material.IsVisibleAt(TestData.Now.AddYears(1)).ShouldBeFalse(); // hidden stays hidden whatever the time
    }

    [Fact]
    public void Hidden_wins_over_a_visible_from_that_has_passed()
    {
        var material = CourseMaterial.Upload(TestData.Id(), TestData.Id(), "t", "k", "application/pdf", 10,
            TestData.Sha, TestData.Now.AddDays(-1), isHidden: true);

        material.IsVisibleAt(TestData.Now).ShouldBeFalse();
    }

    [Fact]
    public void Material_is_visible_and_in_no_week_by_default()
    {
        var material = CourseMaterial.Upload(TestData.Id(), TestData.Id(), "t", "k", "application/pdf", 10, TestData.Sha, null);

        material.IsHidden.ShouldBeFalse();
        material.WeekNumber.ShouldBeNull();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void Material_week_must_be_1_to_12(int week)
    {
        var ex = Should.Throw<DomainException>(() =>
            CourseMaterial.Upload(TestData.Id(), TestData.Id(), "t", "k", "application/pdf", 10, TestData.Sha, null, weekNumber: week));

        ex.Code.ShouldBe("material.week_invalid");
    }

    [Fact]
    public void Material_must_not_be_empty()
    {
        var ex = Should.Throw<DomainException>(() =>
            CourseMaterial.Upload(TestData.Id(), TestData.Id(), "t", "k", "application/pdf", 0, TestData.Sha, null));

        ex.Code.ShouldBe("material.size_invalid");
    }

    // ---- Department / Programme / Announcement / AuditLog ----
    [Fact]
    public void Department_soft_delete_keeps_the_first_timestamp()
    {
        var department = Department.Create("CS", "Computer Science", "Engineering", TestData.Now);

        department.MarkDeleted(TestData.Now.AddDays(1));
        department.MarkDeleted(TestData.Now.AddDays(2));

        department.DeletedAt.ShouldBe(TestData.Now.AddDays(1));
        Should.Throw<DomainException>(() => Department.Create(new string('X', 11), "n", "f", TestData.Now));
    }

    [Fact]
    public void Programme_level_must_be_a_known_value()
    {
        var ex = Should.Throw<DomainException>(() =>
            Programme.Create(TestData.Id(), "BSC-CS", "BSc CS", (ProgrammeLevel)99));

        ex.Code.ShouldBe("programme.level_invalid");
        Programme.Create(TestData.Id(), "BSC-CS", "BSc CS", ProgrammeLevel.PGT).Level.ShouldBe(ProgrammeLevel.PGT);
    }

    [Fact]
    public void Announcement_can_be_global_or_for_one_offering()
    {
        var global = Announcement.Publish(null, TestData.Id(), "Hello", "Body", TestData.Now);
        var offering = TestData.Id();
        var scoped = Announcement.Publish(offering, TestData.Id(), "Hello", "Body", TestData.Now);

        global.OfferingId.ShouldBeNull();
        scoped.OfferingId.ShouldBe(offering);
        Should.Throw<DomainException>(() => Announcement.Publish(Guid.Empty, TestData.Id(), "t", "b", TestData.Now));
    }

    [Fact]
    public void Audit_log_requires_an_action_and_cuts_a_long_correlation_id()
    {
        var log = AuditLog.Record(AuditActions.GradePublish, TestData.Now, null, "Grade", "id", null, null, null,
            new string('c', 500));

        log.CorrelationId!.Length.ShouldBe(AuditLog.CorrelationIdMaxLength);
        Should.Throw<DomainException>(() =>
            AuditLog.Record(" ", TestData.Now, null, null, null, null, null, null, null));
    }
}
