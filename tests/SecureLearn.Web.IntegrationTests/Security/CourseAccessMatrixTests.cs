using SecureLearn.Application.Abstractions;
using SecureLearn.Domain.Constants;
using SecureLearn.Infrastructure.Security;

namespace SecureLearn.Web.IntegrationTests.Security;

/// <summary>No database: the dictionary inside <c>CourseAccessService</c> must equal the documented matrix, cell by cell.</summary>
public sealed class CourseAccessMatrixTests
{
    [Fact]
    public void Every_course_action_has_an_entry_and_nothing_else_is_listed()
    {
        CourseAccessService.Matrix.Keys.OrderBy(k => k).ShouldBe(ExpectedMatrix.AllActions.OrderBy(a => a));
    }

    [Fact]
    public void Every_role_by_action_cell_matches_the_documented_matrix()
    {
        foreach (var role in RoleNames.All)
        {
            foreach (var action in ExpectedMatrix.AllActions)
            {
                CourseAccessService.IsAllowed(role, action)
                    .ShouldBe(ExpectedMatrix.Allows(role, action), $"{role} x {action}");
            }
        }
    }

    [Fact]
    public void A_completed_student_may_only_view_content()
    {
        foreach (var action in ExpectedMatrix.AllActions)
        {
            CourseAccessService.CompletedStudentActions.Contains(action)
                .ShouldBe(ExpectedMatrix.ForCompletedStudent(action) == CourseAccessDecision.Allowed, $"completed student x {action}");
        }

        CourseAccessService.CompletedStudentActions.ShouldBe([CourseAction.ViewContent]);
    }

    [Fact]
    public void Only_roles_that_exist_appear_in_the_matrix()
    {
        foreach (var roles in CourseAccessService.Matrix.Values)
        {
            roles.ShouldBeSubsetOf(RoleNames.All);
        }
    }

    [Fact]
    public void Separation_of_duties_cells_hold()
    {
        CourseAccessService.IsAllowed(RoleNames.TA, CourseAction.PublishGrade).ShouldBeFalse("a TA never publishes");
        CourseAccessService.IsAllowed(RoleNames.CourseDirector, CourseAction.PublishGrade).ShouldBeFalse("a CD cannot publish");
        CourseAccessService.IsAllowed(RoleNames.CourseDirector, CourseAction.ViewContent).ShouldBeFalse("a CD cannot view materials");
        CourseAccessService.IsAllowed(RoleNames.CourseDirector, CourseAction.UploadMaterial).ShouldBeFalse("a CD cannot upload");
        CourseAccessService.IsAllowed(RoleNames.CourseDirector, CourseAction.EditGrade).ShouldBeTrue();
        foreach (var action in Enum.GetValues<CourseAction>())
        {
            CourseAccessService.IsAllowed(RoleNames.SystemAdmin, action).ShouldBeFalse($"SysAdmin x {action}");
            CourseAccessService.IsAllowed(RoleNames.StudentsAdmin, action).ShouldBeFalse($"StudentsAdmin x {action}");
        }
    }
}
