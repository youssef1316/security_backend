using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Enums;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Domain.Tests.Entities;

public sealed class GradeTests
{
    private static readonly Guid Submission = TestData.Id();
    private static readonly Guid Ta = TestData.Id();
    private static readonly Guid Lecturer = TestData.Id();
    private static readonly Guid Director = TestData.Id();

    private static Grade NewDraft(decimal mark = 70m, decimal max = 100m) =>
        Grade.Assign(Submission, Ta, mark, max, "ok", TestData.Now);

    [Fact]
    public void Assign_creates_a_draft_graded_by_the_grader()
    {
        var grade = NewDraft();

        grade.Status.ShouldBe(GradeStatus.Draft);
        grade.IsPublished.ShouldBeFalse();
        grade.GradedBy.ShouldBe(Ta);
        grade.UpdatedBy.ShouldBe(Ta);
        grade.PublishedBy.ShouldBeNull();
        grade.ReleasedAt.ShouldBeNull();
        grade.Id.ShouldNotBe(Guid.Empty);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50.5)]
    [InlineData(100)]
    public void Assign_accepts_marks_from_zero_up_to_and_including_the_maximum(double mark)
    {
        var grade = NewDraft((decimal)mark);

        grade.Mark.ShouldBe((decimal)mark);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(100.01)]
    [InlineData(1000)]
    public void Assign_rejects_marks_outside_the_range(double mark)
    {
        var ex = Should.Throw<DomainException>(() => NewDraft((decimal)mark));

        ex.Code.ShouldBe("grade.mark_out_of_range");
    }

    [Fact]
    public void Assign_rejects_more_than_two_decimal_places()
    {
        var ex = Should.Throw<DomainException>(() => NewDraft(70.123m));

        ex.Code.ShouldBe("grade.mark_precision");
    }

    [Fact]
    public void Assign_rejects_feedback_longer_than_the_column()
    {
        var ex = Should.Throw<DomainException>(() =>
            Grade.Assign(Submission, Ta, 10m, 100m, new string('x', Grade.FeedbackMaxLength + 1), TestData.Now));

        ex.Code.ShouldBe("grade.feedback_invalid");
    }

    [Fact]
    public void Edit_changes_mark_feedback_and_editor()
    {
        var grade = NewDraft();
        var later = TestData.Now.AddHours(1);

        grade.Edit(Director, 80m, 100m, "better", later);

        grade.Mark.ShouldBe(80m);
        grade.Feedback.ShouldBe("better");
        grade.UpdatedBy.ShouldBe(Director);
        grade.UpdatedAt.ShouldBe(later);
        grade.GradedBy.ShouldBe(Ta);
    }

    [Fact]
    public void Edit_with_an_invalid_mark_leaves_the_grade_unchanged()
    {
        var grade = NewDraft(60m);

        Should.Throw<DomainException>(() => grade.Edit(Director, 101m, 100m, "x", TestData.Now));

        grade.Mark.ShouldBe(60m);
        grade.Feedback.ShouldBe("ok");
    }

    [Fact]
    public void Publish_releases_the_grade()
    {
        var grade = NewDraft();
        var at = TestData.Now.AddDays(1);

        grade.Publish(Lecturer, at);

        grade.Status.ShouldBe(GradeStatus.Published);
        grade.IsPublished.ShouldBeTrue();
        grade.PublishedBy.ShouldBe(Lecturer);
        grade.ReleasedAt.ShouldBe(at);
        grade.UpdatedBy.ShouldBe(Lecturer);
    }

    [Fact]
    public void Publishing_twice_is_rejected_and_keeps_the_first_release()
    {
        var grade = NewDraft();
        var first = TestData.Now.AddDays(1);
        grade.Publish(Lecturer, first);

        var ex = Should.Throw<DomainException>(() => grade.Publish(TestData.Id(), first.AddDays(1)));

        ex.Code.ShouldBe("grade.already_published");
        grade.PublishedBy.ShouldBe(Lecturer);
        grade.ReleasedAt.ShouldBe(first);
    }
}
