using SecureLearn.Application.Features.Auth;

namespace SecureLearn.Application.Tests.Features.Auth;

public sealed class AuthValidatorTests
{
    [Fact]
    public void Login_requires_both_fields_and_caps_the_password_length()
    {
        var validator = new LoginRequestValidator();

        validator.Validate(new LoginRequest("a@example.edu", "pw")).IsValid.ShouldBeTrue();
        validator.Validate(new LoginRequest("", "pw")).IsValid.ShouldBeFalse();
        validator.Validate(new LoginRequest("a@example.edu", null)).IsValid.ShouldBeFalse();
        validator.Validate(new LoginRequest("a@example.edu", new string('x', 129))).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Change_password_requires_a_different_new_password()
    {
        var validator = new ChangePasswordRequestValidator();

        validator.Validate(new ChangePasswordRequest("old-pw", "new-pw")).IsValid.ShouldBeTrue();
        validator.Validate(new ChangePasswordRequest("same", "same")).IsValid.ShouldBeFalse();
        validator.Validate(new ChangePasswordRequest("old", "")).IsValid.ShouldBeFalse();
    }
}
