using System.Security.Claims;
using CollectionsUltimate.Api.Security;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

public class AccountLinkRulesTests
{
    private static ClaimsPrincipal User(string? emailVerified)
    {
        var claims = new List<Claim> { new("sub", "auth0|new"), new("email", "reader@example.com") };
        if (emailVerified is not null)
            claims.Add(new Claim("email_verified", emailVerified));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
    }

    [Fact]
    public void Verified_email_can_claim_an_account_never_signed_in_to()
        => Assert.True(AccountLinkRules.CanLinkByEmail(existingAuth0Sub: null, User("true")));

    [Fact]
    public void Account_already_tied_to_a_sign_in_is_never_taken_over()
        => Assert.False(AccountLinkRules.CanLinkByEmail("google-oauth2|owner", User("true")));

    [Theory]
    [InlineData("false")]
    [InlineData(null)]
    public void Unverified_email_cannot_claim_an_account(string? verified)
        => Assert.False(AccountLinkRules.CanLinkByEmail(existingAuth0Sub: null, User(verified)));
}
