using Microsoft.AspNetCore.Identity;
using SecureLearn.Domain.Entities;
using SecureLearn.Infrastructure.Identity;

namespace SecureLearn.Web.IntegrationTests.Identity;

/// <summary>The custom password rules, tested without a database.</summary>
public sealed class PasswordRuleTests
{
    private static User Sam() => User.Create("sam.learner@example.edu", "Samira El-Learner", null, null);

    private static List<string> Codes(string password) =>
        UserDataPasswordValidator.Check(password, Sam()).Select(e => e.Code).ToList();

    [Theory]
    [InlineData("xx-sam.learner@example.edu-1A")] // whole email
    [InlineData("Sam.Learner-Rocks-2024-Zq")] // email local part, any case
    [InlineData("Plum-SAMIRA-Tree-77!")] // first name
    [InlineData("Plum-el-learner-Tree-77!")] // name parts split on '-'
    [InlineData("Plum-Learner-Tree-77!")] // a word of the full name
    public void A_password_containing_the_users_email_or_name_is_rejected(string password) =>
        Codes(password).ShouldContain(UserDataPasswordValidator.ContainsUserDataCode);

    [Fact]
    public void Short_name_fragments_do_not_reject_ordinary_passwords()
    {
        var user = User.Create("al@example.edu", "Al Li", null, null);

        UserDataPasswordValidator.Check("Walnut-Harbour-Sketch-92#", user).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("Password123!")]
    [InlineData("P@ssw0rd!2024")]
    [InlineData("Qwerty123456!")]
    [InlineData("Welcome12345!")]
    [InlineData("iloveyou2024!X")]
    [InlineData("Admin-1234567!")]
    [InlineData("MyPassword-Is-Great-9!")] // contains "password"
    public void Common_passwords_are_rejected_even_with_digits_symbols_or_look_alike_letters(string password) =>
        Codes(password).ShouldContain(UserDataPasswordValidator.TooCommonCode);

    [Theory]
    [InlineData("Giraffe-Lamp-Table-47!")]
    [InlineData("Walnut-Harbour-Sketch-92#")]
    [InlineData("correct-Horse-battery-8Staple")]
    public void Uncommon_passwords_without_user_data_pass(string password) =>
        Codes(password).ShouldBeEmpty();

    [Fact]
    public async Task The_validator_reports_through_the_Identity_interface()
    {
        var validator = new UserDataPasswordValidator();

        var bad = await validator.ValidateAsync(null!, Sam(), "sam.learner@example.edu-Aa1!");
        var good = await validator.ValidateAsync(null!, Sam(), "Giraffe-Lamp-Table-47!");

        bad.Succeeded.ShouldBeFalse();
        good.ShouldBe(IdentityResult.Success);
    }

    [Fact]
    public void The_embedded_common_password_list_loads_offline()
    {
        CommonPasswords.IsCommon("123456").ShouldBeTrue();
        CommonPasswords.IsCommon("").ShouldBeFalse();
    }
}
