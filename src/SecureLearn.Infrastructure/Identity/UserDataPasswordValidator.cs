using Microsoft.AspNetCore.Identity;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Identity;

/// <summary>
/// Extra password rules on top of Identity's length/character rules (guide section 9.1): the password must not contain
/// the user's email, the part of the email before the @, the user name, or any word of the full name, and must not be
/// on the common-password list. Runs for every set/change of a password (and for generated temporary passwords, D61).
/// </summary>
internal sealed class UserDataPasswordValidator : IPasswordValidator<User>
{
    public const string ContainsUserDataCode = "PasswordContainsUserData";
    public const string TooCommonCode = "PasswordTooCommon";

    // Words shorter than this ("Al", "Li") would reject far too many harmless passwords.
    private const int MinPartLength = 3;

    public Task<IdentityResult> ValidateAsync(UserManager<User> manager, User user, string? password)
    {
        ArgumentNullException.ThrowIfNull(user);

        var errors = Check(password, user);
        return Task.FromResult(errors.Count == 0 ? IdentityResult.Success : IdentityResult.Failed([.. errors]));
    }

    internal static List<IdentityError> Check(string? password, User user)
    {
        var errors = new List<IdentityError>();
        if (string.IsNullOrEmpty(password))
        {
            return errors; // "required" is Identity's own rule
        }

        if (ContainsUserData(password, user))
        {
            errors.Add(new IdentityError
            {
                Code = ContainsUserDataCode,
                Description = "The password must not contain your name or email address.",
            });
        }

        if (CommonPasswords.IsCommon(password))
        {
            errors.Add(new IdentityError
            {
                Code = TooCommonCode,
                Description = "That password is too common. Choose something less guessable.",
            });
        }

        return errors;
    }

    private static bool ContainsUserData(string password, User user)
    {
        foreach (var part in UserParts(user))
        {
            if (password.Contains(part, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<string> UserParts(User user)
    {
        foreach (var whole in new[] { user.Email, user.UserName })
        {
            if (string.IsNullOrWhiteSpace(whole))
            {
                continue;
            }

            yield return whole;
            var at = whole.IndexOf('@', StringComparison.Ordinal);
            if (at >= MinPartLength)
            {
                yield return whole[..at];
            }
        }

        foreach (var word in (user.FullName ?? string.Empty).Split(
                     [' ', '\t', '-', '.', ',', '\'', '_'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.Length >= MinPartLength)
            {
                yield return word;
            }
        }
    }
}
