using System.Net;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Tests.Entities;

public sealed class AuthEntityTests
{
    private static readonly string Hash = new('a', 64);
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_new_user_has_no_temporary_password_flag()
    {
        var user = User.Create("a@example.edu", "Ann Example", null, null);

        user.MustChangePassword.ShouldBeFalse();
        user.TempPasswordExpiresAt.ShouldBeNull();
        user.IsTemporaryPasswordExpiredAt(Now).ShouldBeFalse();
    }

    [Fact]
    public void Changing_the_department_replaces_it_and_an_empty_id_is_refused()
    {
        var user = User.Create("a@example.edu", "Ann Example", null, null);
        var department = Guid.NewGuid();

        user.ChangeDepartment(department);

        user.DepartmentId.ShouldBe(department);
        user.FullName.ShouldBe("Ann Example"); // nothing else changes
        Should.Throw<DomainException>(() => user.ChangeDepartment(Guid.Empty)).Code.ShouldBe("user.department_invalid");
        user.DepartmentId.ShouldBe(department);
    }

    [Fact]
    public void A_temporary_password_expires_at_its_deadline_and_clearing_it_resets_both_fields()
    {
        var user = User.Create("a@example.edu", "Ann Example", null, null);

        user.RequireInitialPasswordChange(Now.AddHours(72));

        user.MustChangePassword.ShouldBeTrue();
        user.TempPasswordExpiresAt.ShouldBe(Now.AddHours(72));
        user.IsTemporaryPasswordExpiredAt(Now.AddHours(71)).ShouldBeFalse();
        user.IsTemporaryPasswordExpiredAt(Now.AddHours(72)).ShouldBeTrue();

        user.ClearTemporaryPassword();

        user.MustChangePassword.ShouldBeFalse();
        user.TempPasswordExpiresAt.ShouldBeNull();
        user.IsTemporaryPasswordExpiredAt(Now.AddDays(30)).ShouldBeFalse();
    }

    [Fact]
    public void A_session_keeps_its_encrypted_ticket_and_rejects_an_empty_one()
    {
        var session = UserSession.Start(Guid.NewGuid(), Hash, IPAddress.Loopback, "agent", Now, Now.AddHours(8));
        session.TicketData.ShouldBeNull();

        session.SetTicket([1, 2, 3]);

        session.TicketData.ShouldBe([1, 2, 3]);
        Should.Throw<DomainException>(() => session.SetTicket([]));
    }

    [Fact]
    public void A_revoked_role_can_be_reinstated_but_an_active_one_cannot()
    {
        var admin = Guid.NewGuid();
        var role = UserRole.Global(Guid.NewGuid(), Guid.NewGuid(), null, Now.AddDays(-10));
        Should.Throw<DomainException>(() => role.Reinstate(admin, Now)).Code.ShouldBe("user_role.already_active");

        role.Revoke(Now);
        role.IsValidAt(Now.AddMinutes(1)).ShouldBeFalse();

        role.Reinstate(admin, Now.AddHours(1));

        role.IsValidAt(Now.AddHours(1)).ShouldBeTrue();
        role.ValidUntil.ShouldBeNull();
        role.AssignedBy.ShouldBe(admin);
        role.ValidFrom.ShouldBe(Now.AddHours(1));
    }

    [Fact]
    public void A_staff_role_can_be_reinstated_with_a_new_end_date_that_must_lie_after_now()
    {
        var offering = Guid.NewGuid();
        var role = UserRole.ForOffering(Guid.NewGuid(), Guid.NewGuid(), offering, Guid.NewGuid(), Now.AddDays(-10), null);
        role.Revoke(Now);

        Should.Throw<DomainException>(() => role.Reinstate(Guid.NewGuid(), Now.AddHours(1), Now.AddHours(1))).Code.ShouldBe("user_role.invalid_period");
        role.IsValidAt(Now.AddHours(1)).ShouldBeFalse(); // the failed attempt changed nothing

        role.Reinstate(Guid.NewGuid(), Now.AddHours(1), Now.AddDays(30));

        role.ValidFrom.ShouldBe(Now.AddHours(1));
        role.ValidUntil.ShouldBe(Now.AddDays(30));
        role.IsValidAt(Now.AddDays(31)).ShouldBeFalse();
    }
}
