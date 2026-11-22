using SecureLearn.Application.Common;

namespace SecureLearn.Application.Tests.Common;

public sealed class ErrorsTests
{
    [Fact]
    public void Each_factory_sets_the_matching_kind()
    {
        Errors.Validation("x.invalid", "bad").Kind.ShouldBe(ErrorKind.Validation);
        Errors.NotFound().Kind.ShouldBe(ErrorKind.NotFound);
        Errors.Forbidden().Kind.ShouldBe(ErrorKind.Forbidden);
        Errors.Conflict().Kind.ShouldBe(ErrorKind.Conflict);
        Errors.Unauthorized().Kind.ShouldBe(ErrorKind.Unauthorized);
    }

    [Fact]
    public void Validation_keeps_the_field_messages()
    {
        var fields = new Dictionary<string, string[]> { ["name"] = ["Required."] };

        var error = Errors.Validation("x.invalid", "bad", fields);

        error.Fields.ShouldNotBeNull();
        error.Fields["name"].ShouldBe(["Required."]);
    }

    [Fact]
    public void Defaults_are_generic_and_do_not_leak_details()
    {
        Errors.NotFound().Message.ShouldBe("The requested resource was not found.");
        Errors.Forbidden().Message.ShouldBe("You do not have permission to do this.");
    }
}
