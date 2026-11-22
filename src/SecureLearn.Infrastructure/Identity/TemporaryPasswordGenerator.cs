using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using SecureLearn.Domain.Entities;

namespace SecureLearn.Infrastructure.Identity;

/// <summary>
/// Makes random temporary passwords (design D61): 16 characters from the OS CSPRNG (<see cref="RandomNumberGenerator"/>,
/// never <c>System.Random</c>), at least one upper-case letter, lower-case letter, digit and symbol, and none of the
/// look-alike characters (0 O o 1 l I). Every candidate is also run through ALL the password validators of Identity
/// (length, character classes, unique characters, no name/email fragment, not on the common list), so a generated
/// password can never be refused later. The raw value is only ever handed back to the caller; never log it.
/// </summary>
internal static class TemporaryPasswordGenerator
{
    public const int Length = 16;

    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";   // no I, O
    private const string Lower = "abcdefghijkmnpqrstuvwxyz";   // no l, o
    private const string Digits = "23456789";                   // no 0, 1
    private const string Symbols = "!@#$%&*?-_=+";
    private const string All = Upper + Lower + Digits + Symbols;

    // A random 16-character draw failing a validator (for example by containing a 3-letter piece of the user's name)
    // is very unlikely, and ten fresh draws failing in a row is not a real-world event.
    private const int MaxAttempts = 10;

    /// <summary>One random password with the guaranteed character mix. Not yet checked against the user's data.</summary>
    public static string Generate()
    {
        var characters = new char[Length];
        characters[0] = Pick(Upper);
        characters[1] = Pick(Lower);
        characters[2] = Pick(Digits);
        characters[3] = Pick(Symbols);
        for (var i = 4; i < Length; i++)
        {
            characters[i] = Pick(All);
        }

        // Fisher-Yates shuffle with CSPRNG indexes, so the four guaranteed characters are not always up front.
        for (var i = Length - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (characters[i], characters[j]) = (characters[j], characters[i]);
        }

        return new string(characters);
    }

    /// <summary>A random password that passes every configured password validator for this user.</summary>
    public static async Task<string> GenerateValidAsync(UserManager<User> users, User user)
    {
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(user);

        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var candidate = Generate();
            var valid = true;
            foreach (var validator in users.PasswordValidators)
            {
                if (!(await validator.ValidateAsync(users, user, candidate)).Succeeded)
                {
                    valid = false;
                    break;
                }
            }

            if (valid)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Could not generate a temporary password that passes the password rules.");
    }

    private static char Pick(string alphabet) => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
}
