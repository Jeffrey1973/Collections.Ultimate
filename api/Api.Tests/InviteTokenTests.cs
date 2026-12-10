using CollectionsUltimate.Api.Invites;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

public class InviteTokenTests
{
    [Fact]
    public void Tokens_are_unique_url_safe_and_recognised()
    {
        var tokens = Enumerable.Range(0, 50).Select(_ => InviteToken.Create()).ToList();
        Assert.Equal(tokens.Count, tokens.Distinct().Count());
        Assert.All(tokens, t => Assert.True(InviteToken.LooksValid(t), t));
    }

    public static TheoryData<string?> Malformed => new()
    {
        null,
        "",
        "short",
        new string('a', 42) + "/",   // right length, but not URL-safe
        new string('a', 42) + "=",
        new string('a', 44),          // one too long
        new string('a', 42),          // one too short
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public void Malformed_tokens_are_rejected(string? token)
    {
        Assert.False(InviteToken.LooksValid(token));
    }

    [Fact]
    public void Hash_is_stable_hex_and_not_the_token()
    {
        var token = InviteToken.Create();
        var hash = InviteToken.Hash(token);
        Assert.Equal(hash, InviteToken.Hash(token));
        Assert.Equal(64, hash.Length);
        Assert.Matches("^[0-9a-f]{64}$", hash);
        Assert.DoesNotContain(token, hash);
    }
}
