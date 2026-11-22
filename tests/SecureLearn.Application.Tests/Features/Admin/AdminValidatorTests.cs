using SecureLearn.Application.Features.Admin;

namespace SecureLearn.Application.Tests.Features.Admin;

public sealed class AdminValidatorTests
{
    private static readonly CreateUserRequestValidator Create = new();
    private static readonly UpdateUserRequestValidator Update = new();
    private static readonly ListUsersQueryValidator List = new();
    private static readonly AssignRoleRequestValidator Assign = new();

    [Fact]
    public void A_valid_create_request_passes_with_or_without_a_marker_role()
    {
        Create.Validate(new CreateUserRequest("a@example.edu", "Ann Lee", "U-1", Guid.NewGuid(), "TA")).IsValid.ShouldBeTrue();
        Create.Validate(new CreateUserRequest("a@example.edu", "Ann Lee", null, null, null)).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null, "Ann Lee", null)]
    [InlineData("not-an-email", "Ann Lee", null)]
    [InlineData("a@example.edu", null, null)]
    [InlineData("a@example.edu", "   ", null)]
    [InlineData("a@example.edu", "Ann Lee", "SystemAdmin")]
    [InlineData("a@example.edu", "Ann Lee", "CourseDirector")]
    [InlineData("a@example.edu", "Ann Lee", "ta")]
    public void Invalid_create_requests_fail(string? email, string? name, string? role) =>
        Create.Validate(new CreateUserRequest(email, name, null, null, role)).IsValid.ShouldBeFalse();

    [Fact]
    public void An_empty_patch_fails_and_a_patch_with_one_field_passes()
    {
        Update.Validate(new UpdateUserRequest(null, null, null, null)).IsValid.ShouldBeFalse();
        Update.Validate(new UpdateUserRequest(null, null, null, false)).IsValid.ShouldBeTrue();
        Update.Validate(new UpdateUserRequest("Ann Lee", null, null, null)).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(1, 20, true)]
    [InlineData(1, 100, true)]
    [InlineData(1, 101, false)]
    [InlineData(1, 0, false)]
    [InlineData(0, 20, false)]
    public void Paging_limits_are_enforced(int page, int pageSize, bool valid) =>
        List.Validate(new ListUsersQuery(null, page, pageSize)).IsValid.ShouldBe(valid);

    [Theory]
    [InlineData("CourseDirector", true)]
    [InlineData("StudentsAdmin", true)]
    [InlineData("SystemAdmin", true)]
    [InlineData("TA", false)]
    [InlineData("Lecturer", false)]
    [InlineData("Student", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_the_three_assignable_roles_pass(string? role, bool valid) =>
        Assign.Validate(new AssignRoleRequest(role)).IsValid.ShouldBe(valid);
}
