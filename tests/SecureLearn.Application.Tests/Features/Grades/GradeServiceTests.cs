using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SecureLearn.Application.Abstractions;
using SecureLearn.Application.Common;
using SecureLearn.Application.Features.Completion;
using SecureLearn.Application.Features.Grades;
using SecureLearn.Domain.Constants;
using SecureLearn.Domain.Entities;
using SecureLearn.Domain.Exceptions;

namespace SecureLearn.Application.Tests.Features.Grades;

/// <summary>The grade rules at service level with fake ports (HTTP behaviour and the real database: integration tests).</summary>
public sealed class GradeServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly IGradeGateway _gateway = Substitute.For<IGradeGateway>();
    private readonly IAssignmentGateway _assignments = Substitute.For<IAssignmentGateway>();
    private readonly IAnnouncementGateway _announcements = Substitute.For<IAnnouncementGateway>();
    private readonly ICompletionGateway _completionGateway = Substitute.For<ICompletionGateway>();
    private readonly IAuditLogger _audit = Substitute.For<IAuditLogger>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IClock _clock = Substitute.For<IClock>();
    private readonly Guid _actor = Guid.NewGuid();
    private readonly Guid _offering = Guid.NewGuid();
    private readonly Guid _submission = Guid.NewGuid();
    private readonly Guid _assignment = Guid.NewGuid();
    private readonly GradeService _service;

    public GradeServiceTests()
    {
        _currentUser.UserId.Returns(_actor);
        _clock.UtcNow.Returns(Now);
        _unitOfWork.TrySaveChangesAsync(Arg.Any<CancellationToken>()).Returns(true);
        _gateway.FindContextAsync(_offering, _submission, Arg.Any<CancellationToken>())
            .Returns(new GradeContext(_submission, _assignment, Guid.NewGuid(), 100m));
        // CompletionService is a plain class (not mockable): the real one runs on a fake gateway that knows no offering, so it does nothing
        // unless a test teaches it otherwise (its own rules are tested in CompletionServiceTests).
        var completion = new CompletionService(_completionGateway, _audit, _unitOfWork, _clock);
        _service = new GradeService(
            _gateway, _assignments, _announcements, completion, _audit, _unitOfWork, _currentUser, _clock, NullLogger<GradeService>.Instance);
    }

    private Grade Draft(decimal mark = 50m) => Grade.Assign(_submission, Guid.NewGuid(), mark, 100m, "fb", Now);

    private Grade Published(decimal mark = 50m)
    {
        var grade = Draft(mark);
        grade.Publish(Guid.NewGuid(), Now);
        return grade;
    }

    private void Existing(Grade? grade) => _gateway.FindForUpdateAsync(_submission, Arg.Any<CancellationToken>()).Returns(grade);

    private async Task NothingWasWrittenAsync()
    {
        _audit.DidNotReceiveWithAnyArgs().Add(default!);
        await _unitOfWork.DidNotReceiveWithAnyArgs().SaveChangesAsync(default);
        await _unitOfWork.DidNotReceiveWithAnyArgs().TrySaveChangesAsync(default);
    }

    // ---------- edit (Course Director) ----------

    [Fact]
    public async Task Edit_without_if_match_is_428_and_touches_nothing()
    {
        var result = await _service.EditAsync(_offering, _submission, null, new EditGradeRequest(60m, null), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.PreconditionRequired);
        await _gateway.DidNotReceiveWithAnyArgs().FindForUpdateAsync(default, default);
        await NothingWasWrittenAsync();
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("*")]
    [InlineData("W/\"0\"")]
    public async Task Edit_with_a_malformed_if_match_is_a_validation_error(string header)
    {
        var result = await _service.EditAsync(_offering, _submission, header, new EditGradeRequest(60m, null), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Validation);
        await NothingWasWrittenAsync();
    }

    [Fact]
    public async Task Edit_with_a_stale_version_is_a_conflict_and_writes_nothing()
    {
        var grade = Published();
        Existing(grade);

        var result = await _service.EditAsync(_offering, _submission, "\"5\"", new EditGradeRequest(60m, null), CancellationToken.None);

        result.Error!.Code.ShouldBe("grade.version_conflict");
        result.Error.Kind.ShouldBe(ErrorKind.Conflict);
        grade.Mark.ShouldBe(50m);
        await NothingWasWrittenAsync();
    }

    [Fact]
    public async Task Edit_of_a_draft_is_a_conflict()
    {
        Existing(Draft());

        var result = await _service.EditAsync(_offering, _submission, "\"0\"", new EditGradeRequest(60m, null), CancellationToken.None);

        result.Error!.Code.ShouldBe("grade.not_published");
        await NothingWasWrittenAsync();
    }

    [Fact]
    public async Task Edit_changes_only_what_is_sent_and_audits_old_and_new_values_in_one_save()
    {
        var grade = Published(50m); // a new entity has version 0
        Existing(grade);
        AuditEntry? entry = null;
        _audit.When(a => a.Add(Arg.Any<AuditEntry>())).Do(call => entry = call.Arg<AuditEntry>());

        var result = await _service.EditAsync(_offering, _submission, "\"0\"", new EditGradeRequest(65m, null), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value!.Mark.ShouldBe(65m);
        result.Value.Feedback.ShouldBe("fb"); // not sent, so kept
        entry!.Action.ShouldBe(AuditActions.GradeUpdate);
        entry.UserId.ShouldBe(_actor);
        entry.OldValues!["mark"].ShouldBe(50m);
        entry.NewValues!["mark"].ShouldBe(65m);
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Edit_with_an_empty_feedback_clears_it()
    {
        Existing(Published());

        var result = await _service.EditAsync(_offering, _submission, "0", new EditGradeRequest(null, ""), CancellationToken.None);

        result.Value!.Feedback.ShouldBeNull();
        result.Value.Mark.ShouldBe(50m);
    }

    [Fact]
    public async Task Edit_of_a_mark_above_the_assignment_maximum_is_refused_by_the_domain_before_saving()
    {
        Existing(Published());

        var thrown = await Should.ThrowAsync<DomainException>(() =>
            _service.EditAsync(_offering, _submission, "0", new EditGradeRequest(100.5m, null), CancellationToken.None));

        thrown.Code.ShouldBe("grade.mark_out_of_range");
        await NothingWasWrittenAsync();
    }

    // ---------- draft (TA / Lecturer) ----------

    [Fact]
    public async Task Assign_of_a_published_grade_is_locked()
    {
        Existing(Published());

        var result = await _service.AssignAsync(_offering, _submission, new AssignGradeRequest(10m, null), CancellationToken.None);

        result.Error!.Code.ShouldBe("grade.published_locked");
        await NothingWasWrittenAsync();
    }

    [Fact]
    public async Task Assign_of_a_submission_outside_the_offering_is_not_found()
    {
        var result = await _service.AssignAsync(_offering, Guid.NewGuid(), new AssignGradeRequest(10m, null), CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.NotFound);
        await NothingWasWrittenAsync();
    }

    [Fact]
    public async Task Assign_creates_a_draft_with_one_audit_row_and_a_lost_creation_race_is_a_conflict()
    {
        Existing(null);

        var created = await _service.AssignAsync(_offering, _submission, new AssignGradeRequest(72.5m, "ok"), CancellationToken.None);

        created.Value!.Status.ShouldBe("draft");
        _gateway.Received(1).Add(Arg.Is<Grade>(g => g.Mark == 72.5m && !g.IsPublished));
        _audit.Received(1).Add(Arg.Is<AuditEntry>(a => a.Action == AuditActions.GradeCreate && a.UserId == _actor));

        _unitOfWork.TrySaveChangesAsync(Arg.Any<CancellationToken>()).Returns(false);
        var lost = await _service.AssignAsync(_offering, _submission, new AssignGradeRequest(10m, null), CancellationToken.None);
        lost.Error!.Kind.ShouldBe(ErrorKind.Conflict);
    }

    // ---------- publish all (the only way to publish) ----------

    private void KnownAssignment(string title = "Essay 1") =>
        _assignments.FindForUpdateAsync(_offering, _assignment, Arg.Any<CancellationToken>())
            .Returns(Assignment.Create(_offering, title, null, Now, 100m, _actor));

    [Fact]
    public async Task Bulk_publish_is_one_save_with_one_audit_row_per_grade_plus_the_announcement()
    {
        KnownAssignment();
        var drafts = new[] { Draft(), Draft(), Draft() };
        _gateway.ListDraftsForUpdateAsync(_assignment, Arg.Any<CancellationToken>()).Returns(drafts);

        var result = await _service.PublishAllAsync(_offering, _assignment, CancellationToken.None);

        result.Value!.PublishedCount.ShouldBe(3);
        drafts.ShouldAllBe(g => g.IsPublished && g.PublishedBy == _actor);
        _audit.Received(3).Add(Arg.Is<AuditEntry>(a => a.Action == AuditActions.GradePublish));
        _audit.Received(1).Add(Arg.Is<AuditEntry>(a => a.Action == AuditActions.AnnouncementCreate));
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>()); // grades, announcement and audit rows: one save
    }

    [Fact]
    public async Task Bulk_publish_adds_a_course_wide_announcement_with_no_marks_in_it()
    {
        KnownAssignment("Essay 1");
        _gateway.ListDraftsForUpdateAsync(_assignment, Arg.Any<CancellationToken>()).Returns([Draft(87.5m), Draft(12.25m)]);

        await _service.PublishAllAsync(_offering, _assignment, CancellationToken.None);

        _announcements.Received(1).Add(Arg.Is<Announcement>(a =>
            a.OfferingId == _offering // course-wide: every enrolled student sees the same text
            && a.AuthorId == _actor
            && a.Title == "Grades published: Essay 1"
            && a.Body == "Grades for Essay 1 have been published."
            && !a.Body.Contains("87", StringComparison.Ordinal) && !a.Body.Contains("12.25", StringComparison.Ordinal)
            && a.PublishedAt == Now));
    }

    [Fact]
    public async Task A_long_assignment_title_is_cut_to_fit_the_announcement_title()
    {
        KnownAssignment(new string('t', Assignment.TitleMaxLength));
        _gateway.ListDraftsForUpdateAsync(_assignment, Arg.Any<CancellationToken>()).Returns([Draft()]);

        var result = await _service.PublishAllAsync(_offering, _assignment, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        _announcements.Received(1).Add(Arg.Is<Announcement>(a => a.Title.Length == Announcement.TitleMaxLength));
    }

    [Fact]
    public async Task Bulk_publish_is_refused_with_409_while_a_latest_submission_has_no_grade_and_nothing_is_written()
    {
        KnownAssignment();
        _gateway.CountUngradedLatestSubmissionsAsync(_assignment, Arg.Any<CancellationToken>()).Returns(2);
        _gateway.ListDraftsForUpdateAsync(_assignment, Arg.Any<CancellationToken>()).Returns([Draft()]);

        var result = await _service.PublishAllAsync(_offering, _assignment, CancellationToken.None);

        result.Error!.Kind.ShouldBe(ErrorKind.Conflict);
        result.Error.Code.ShouldBe("grade.ungraded_submissions");
        _announcements.DidNotReceiveWithAnyArgs().Add(default!);
        await _gateway.DidNotReceiveWithAnyArgs().ListDraftsForUpdateAsync(default, default);
        await NothingWasWrittenAsync();
    }

    [Fact]
    public async Task Bulk_publish_with_no_drafts_saves_nothing_and_announces_nothing_and_an_unknown_assignment_is_not_found()
    {
        KnownAssignment();
        _gateway.ListDraftsForUpdateAsync(_assignment, Arg.Any<CancellationToken>()).Returns([]);

        var none = await _service.PublishAllAsync(_offering, _assignment, CancellationToken.None);
        var unknown = await _service.PublishAllAsync(_offering, Guid.NewGuid(), CancellationToken.None);

        none.Value!.PublishedCount.ShouldBe(0);
        unknown.Error!.Kind.ShouldBe(ErrorKind.NotFound);
        _announcements.DidNotReceiveWithAnyArgs().Add(default!);
        await NothingWasWrittenAsync();
    }

    [Fact]
    public async Task Bulk_publish_runs_the_completion_check_for_the_offering_afterwards()
    {
        KnownAssignment();
        _gateway.ListDraftsForUpdateAsync(_assignment, Arg.Any<CancellationToken>()).Returns([Draft()]);

        await _service.PublishAllAsync(_offering, _assignment, CancellationToken.None);

        await _completionGateway.Received(1).FindOfferingAsync(_offering, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_failing_completion_check_never_turns_a_saved_publish_into_an_error()
    {
        KnownAssignment();
        _gateway.ListDraftsForUpdateAsync(_assignment, Arg.Any<CancellationToken>()).Returns([Draft()]);
        _completionGateway.FindOfferingAsync(_offering, Arg.Any<CancellationToken>()).Returns<Task<CompletionOffering?>>(_ => throw new InvalidOperationException("db down"));

        var result = await _service.PublishAllAsync(_offering, _assignment, CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        result.Value!.PublishedCount.ShouldBe(1);
    }
}
