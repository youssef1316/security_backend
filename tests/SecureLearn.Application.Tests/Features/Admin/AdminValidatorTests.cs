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
    [InlineData("a@example.edu", "Ann Lee", "StudentsAdmin")]
    [InlineData("a@example.edu", "Ann Lee", "ta")]
    public void Invalid_create_requests_fail(string? email, string? name, string? role) =>
        Create.Validate(new CreateUserRequest(email, name, null, null, role)).IsValid.ShouldBeFalse();

    // ---- D103 at creation: CourseDirector is allowed but needs a department ----

    [Fact]
    public void Course_director_is_allowed_at_creation_only_with_a_department()
    {
        Create.Validate(new CreateUserRequest("a@example.edu", "Ann Lee", null, Guid.NewGuid(), "CourseDirector")).IsValid.ShouldBeTrue();

        foreach (var department in new Guid?[] { null, Guid.Empty })
        {
            var result = Create.Validate(new CreateUserRequest("a@example.edu", "Ann Lee", null, department, "CourseDirector"));
            result.IsValid.ShouldBeFalse();
            result.Errors.ShouldAllBe(e => e.PropertyName == "DepartmentId"); // one field, no duplicate message
        }
    }

    [Theory]
    [InlineData("Student")]
    [InlineData("TA")]
    [InlineData("Lecturer")]
    public void Other_roles_keep_the_department_optional(string role)
    {
        Create.Validate(new CreateUserRequest("a@example.edu", "Ann Lee", null, null, role)).IsValid.ShouldBeTrue();
        Create.Validate(new CreateUserRequest("a@example.edu", "Ann Lee", null, Guid.NewGuid(), role)).IsValid.ShouldBeTrue();
        Create.Validate(new CreateUserRequest("a@example.edu", "Ann Lee", null, Guid.Empty, role)).IsValid.ShouldBeFalse();
    }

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
    [InlineData("StudentsAdmin", true)]
    [InlineData("SystemAdmin", true)]
    [InlineData("Lecturer", true)]
    [InlineData("TA", false)]
    [InlineData("Student", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_the_assignable_roles_pass(string? role, bool valid) =>
        Assign.Validate(new AssignRoleRequest(role)).IsValid.ShouldBe(valid); // CourseDirector also needs a department: see below

    // ---- D103: the department belongs to the CourseDirector role only ----

    [Fact]
    public void Course_director_needs_a_department()
    {
        Assign.Validate(new AssignRoleRequest("CourseDirector", Guid.NewGuid())).IsValid.ShouldBeTrue();

        var missing = Assign.Validate(new AssignRoleRequest("CourseDirector", null));
        missing.IsValid.ShouldBeFalse();
        missing.Errors.ShouldContain(e => e.PropertyName == "DepartmentId");

        var empty = Assign.Validate(new AssignRoleRequest("CourseDirector", Guid.Empty));
        empty.IsValid.ShouldBeFalse();
        empty.Errors.ShouldContain(e => e.PropertyName == "DepartmentId");
    }

    [Theory]
    [InlineData("Lecturer")]
    [InlineData("StudentsAdmin")]
    [InlineData("SystemAdmin")]
    public void Other_assignable_roles_must_not_carry_a_department(string role)
    {
        Assign.Validate(new AssignRoleRequest(role, null)).IsValid.ShouldBeTrue();

        var result = Assign.Validate(new AssignRoleRequest(role, Guid.NewGuid()));
        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(e => e.PropertyName == "DepartmentId");
    }

    [Fact]
    public void An_unknown_role_reports_only_the_role_even_with_a_department()
    {
        var result = Assign.Validate(new AssignRoleRequest("Wizard", Guid.NewGuid()));

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldAllBe(e => e.PropertyName == "Role");
    }
}
