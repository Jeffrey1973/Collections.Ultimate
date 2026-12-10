using System.Security.Claims;

namespace CollectionsUltimate.Api.Security;

/// <summary>
/// When a first sign-in may take over an account found by email. Kept free of I/O so it can
/// be unit tested.
/// </summary>
public static class AccountLinkRules
{
    /// <summary>
    /// True only when the account has never been tied to a sign-in and the identity provider
    /// says the caller owns the email address. Without both checks, anyone who can sign up
    /// with someone else's address could take over that person's library.
    /// </summary>
    public static bool CanLinkByEmail(string? existingAuth0Sub, ClaimsPrincipal user)
    {
        if (!string.IsNullOrEmpty(existingAuth0Sub))
            return false;

        var verified = user.FindFirstValue("email_verified");
        return string.Equals(verified, "true", StringComparison.OrdinalIgnoreCase);
    }
}
