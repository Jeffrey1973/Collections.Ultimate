using System.Security.Cryptography;
using System.Text;

namespace CollectionsUltimate.Api.Invites;

/// <summary>
/// The secret in an invite link. Only its SHA-256 is stored, so a copy of the database
/// can't be used to join households.
/// </summary>
public static class InviteToken
{
    /// <summary>A new 256-bit secret, URL-safe base64 without padding (43 characters).</summary>
    public static string Create()
        => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Lower-case hex SHA-256 of the token, as stored in AccountInvitation.Token.</summary>
    public static string Hash(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    /// <summary>True for something shaped like a token from <see cref="Create"/>.</summary>
    public static bool LooksValid(string? token)
        => token is { Length: 43 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
