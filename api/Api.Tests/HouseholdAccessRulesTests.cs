using CollectionsUltimate.Api.Security;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

public class HouseholdAccessRulesTests
{
    private static readonly Guid Me = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Someone = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Theory]
    [InlineData("GET", "/api/households/{householdId:guid}/items", HouseholdAccessLevel.Read)]
    [InlineData("POST", "/api/households/{householdId:guid}/locations", HouseholdAccessLevel.Write)]
    [InlineData("DELETE", "/api/items/{itemId:guid}", HouseholdAccessLevel.Write)]
    [InlineData("PUT", "/api/households/{householdId:guid}", HouseholdAccessLevel.Owner)]
    [InlineData("DELETE", "/api/households/{householdId:guid}", HouseholdAccessLevel.Owner)]
    [InlineData("POST", "/api/households/{householdId:guid}/members", HouseholdAccessLevel.Owner)]
    [InlineData("PATCH", "/api/households/{householdId:guid}/members/{accountId:guid}", HouseholdAccessLevel.Owner)]
    [InlineData("POST", "/api/accounts/{accountId:guid}/households/{householdId:guid}", HouseholdAccessLevel.Owner)]
    [InlineData("POST", "/api/households/{householdId:guid}/invites", HouseholdAccessLevel.Owner)]
    [InlineData("GET", "/api/households/{householdId:guid}/invites", HouseholdAccessLevel.Owner)]
    [InlineData("DELETE", "/api/households/{householdId:guid}/invites/{inviteId:guid}", HouseholdAccessLevel.Owner)]
    public void Required_level_follows_method_and_route(string method, string pattern, HouseholdAccessLevel expected)
    {
        Assert.Equal(expected, HouseholdAccessRules.RequiredLevel(method, pattern, Me, Someone));
    }

    [Fact]
    public void Members_may_remove_themselves_but_only_owners_remove_others()
    {
        const string pattern = "/api/households/{householdId:guid}/members/{accountId:guid}";
        Assert.Equal(HouseholdAccessLevel.Read, HouseholdAccessRules.RequiredLevel("DELETE", pattern, Me, Me));
        Assert.Equal(HouseholdAccessLevel.Owner, HouseholdAccessRules.RequiredLevel("DELETE", pattern, Me, Someone));
    }

    [Theory]
    [InlineData(null, HouseholdAccessLevel.Read, false)]
    [InlineData("ReadOnly", HouseholdAccessLevel.Read, true)]
    [InlineData("ReadOnly", HouseholdAccessLevel.Write, false)]
    [InlineData("Member", HouseholdAccessLevel.Write, true)]
    [InlineData("Member", HouseholdAccessLevel.Owner, false)]
    [InlineData("owner", HouseholdAccessLevel.Owner, true)]
    public void Allows_matches_roles(string? role, HouseholdAccessLevel required, bool expected)
    {
        Assert.Equal(expected, HouseholdAccessRules.Allows(role, required));
    }

    [Theory]
    [InlineData("/api/households/{householdId:guid}/members/{accountId:guid}", "/api/households/{householdId}/members/{accountId}")]
    [InlineData("api/households/{householdId}", "/api/households/{householdId}")]
    [InlineData("/api/me/preferences/{key}", "/api/me/preferences/{key}")]
    public void Normalize_drops_route_constraints(string input, string expected)
    {
        Assert.Equal(expected, HouseholdAccessRules.Normalize(input));
    }
}
