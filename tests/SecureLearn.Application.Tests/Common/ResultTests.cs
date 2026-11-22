using SecureLearn.Application.Common;

namespace SecureLearn.Application.Tests.Common;

public sealed class ResultTests
{
    [Fact]
    public void Ok_with_value_is_success_and_holds_the_value()
    {
        var result = Result<int>.Ok(42);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ShouldBe(42);
        result.Error.ShouldBeNull();
    }

    [Fact]
    public void Fail_with_value_type_carries_the_error_and_no_value()
    {
        var error = Errors.NotFound("grade.not_found");

        var result = Result<string>.Fail(error);

        result.IsSuccess.ShouldBeFalse();
        result.Error.ShouldBe(error);
        result.Value.ShouldBeNull();
    }

    [Fact]
    public void Result_without_value_reports_success_and_failure()
    {
        Result.Ok().IsSuccess.ShouldBeTrue();
        Result.Fail(Errors.Forbidden()).IsSuccess.ShouldBeFalse();
    }

    [Fact]
    public void A_default_result_is_a_success()
    {
        default(Result).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void Fail_rejects_a_null_error()
    {
        Should.Throw<ArgumentNullException>(() => Result.Fail(null!));
        Should.Throw<ArgumentNullException>(() => Result<int>.Fail(null!));
    }
}
