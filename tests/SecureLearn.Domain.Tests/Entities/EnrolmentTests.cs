using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Tests.Entities;

public sealed class EnrolmentTests
{
    private static Enrolment NewEnrolment() =>
        Enrolment.Enrol(TestData.Id(), TestData.Id(), TestData.Id(), TestData.Now);

    private static Enrolment InStatus(EnrolmentStatus status)
    {
        var enrolment = NewEnrolment();
        switch (status)
        {
            case EnrolmentStatus.Withdrawn:
                enrolment.ChangeStatus(EnrolmentStatus.Withdrawn);
                break;
            case EnrolmentStatus.Completed:
                enrolment.ChangeStatus(EnrolmentStatus.Completed);
                break;
            default:
                break;
        }

        return enrolment;
    }

    [Fact]
    public void New_enrolment_is_active()
    {
        var enrolment = NewEnrolment();

        enrolment.Status.ShouldBe(EnrolmentStatus.Active);
        enrolment.EnrolledAt.ShouldBe(TestData.Now);
    }

    [Theory]
    [InlineData(EnrolmentStatus.Active, EnrolmentStatus.Withdrawn)]
    [InlineData(EnrolmentStatus.Active, EnrolmentStatus.Completed)]
    [InlineData(EnrolmentStatus.Withdrawn, EnrolmentStatus.Active)]
    public void Allowed_transitions_work(EnrolmentStatus from, EnrolmentStatus to)
    {
        var enrolment = InStatus(from);

        enrolment.ChangeStatus(to);

        enrolment.Status.ShouldBe(to);
    }

    [Theory]
    [InlineData(EnrolmentStatus.Active, EnrolmentStatus.Active)]
    [InlineData(EnrolmentStatus.Withdrawn, EnrolmentStatus.Withdrawn)]
    [InlineData(EnrolmentStatus.Withdrawn, EnrolmentStatus.Completed)]
    [InlineData(EnrolmentStatus.Completed, EnrolmentStatus.Active)]
    [InlineData(EnrolmentStatus.Completed, EnrolmentStatus.Withdrawn)]
    [InlineData(EnrolmentStatus.Completed, EnrolmentStatus.Completed)]
    public void Other_transitions_are_rejected_and_keep_the_status(EnrolmentStatus from, EnrolmentStatus to)
    {
        var enrolment = InStatus(from);

        var ex = Should.Throw<DomainException>(() => enrolment.ChangeStatus(to));

        ex.Code.ShouldBe("enrolment.invalid_transition");
        enrolment.Status.ShouldBe(from);
    }

    [Fact]
    public void Enrol_rejects_empty_ids()
    {
        Should.Throw<DomainException>(() => Enrolment.Enrol(Guid.Empty, TestData.Id(), TestData.Id(), TestData.Now));
        Should.Throw<DomainException>(() => Enrolment.Enrol(TestData.Id(), Guid.Empty, TestData.Id(), TestData.Now));
        Should.Throw<DomainException>(() => Enrolment.Enrol(TestData.Id(), TestData.Id(), Guid.Empty, TestData.Now));
    }
}
