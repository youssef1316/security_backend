using SecureLearn.Application.Features.Materials;

namespace SecureLearn.Application.Tests.Features.Materials;

public sealed class MaterialValidatorTests
{
    private static readonly UploadMaterialRequestValidator Upload = new();
    private static readonly SetMaterialVisibilityRequestValidator Visibility = new();

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    [InlineData(12)]
    public void A_week_from_1_to_12_or_none_is_valid(int? week) => Upload.Validate(new UploadMaterialRequest("t", null, week)).IsValid.ShouldBeTrue();

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    [InlineData(-1)]
    public void A_week_outside_1_to_12_is_invalid(int week) => Upload.Validate(new UploadMaterialRequest("t", null, week)).IsValid.ShouldBeFalse();

    [Fact]
    public void The_visibility_body_needs_the_hidden_flag()
    {
        Visibility.Validate(new SetMaterialVisibilityRequest(true)).IsValid.ShouldBeTrue();
        Visibility.Validate(new SetMaterialVisibilityRequest(false)).IsValid.ShouldBeTrue();
        Visibility.Validate(new SetMaterialVisibilityRequest(null)).IsValid.ShouldBeFalse();
    }
}
