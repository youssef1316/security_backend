using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace SecureLearn.Infrastructure.Identity;

/// <summary>Random secrets from the OS CSPRNG and their SHA-256 hashes. Only hashes are ever stored.</summary>
internal static class SessionKey
{
    /// <summary>32 random bytes (256 bits), URL-safe Base64 text (43 characters).</summary>
    public static string NewSecret() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    /// <summary>Lower-case hex SHA-256 of the text, as stored in <c>ticket_key_hash</c> / <c>token_hash</c>.</summary>
    public static string Hash(string secret) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
}
