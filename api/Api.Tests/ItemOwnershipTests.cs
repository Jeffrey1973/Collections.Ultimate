using CollectionsUltimate.Application.Abstractions;
using CollectionsUltimate.Infrastructure.Search;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

/// <summary>The ownership split the library page asks for: still owned or previously owned.</summary>
public class ItemOwnershipTests
{
    [Theory]
    [InlineData("active", ItemOwnership.Active)]
    [InlineData("Active", ItemOwnership.Active)]
    [InlineData("previous", ItemOwnership.PreviouslyOwned)]
    [InlineData("previouslyOwned", ItemOwnership.PreviouslyOwned)]
    [InlineData(null, ItemOwnership.Any)]
    [InlineData("", ItemOwnership.Any)]
    [InlineData("something else", ItemOwnership.Any)]
    public void Reads_the_ownership_query_value(string? value, ItemOwnership expected)
        => Assert.Equal(expected, ItemOwnershipParser.Parse(value));

    [Fact]
    public void Typo_tolerant_search_filters_by_household_and_ownership()
    {
        var household = Guid.Parse("11111111-2222-3333-4444-555555555555");
        Assert.Equal("householdId = \"11111111-2222-3333-4444-555555555555\"",
            MeilisearchService.BuildFilter(household, ItemOwnership.Any));
        Assert.Equal("householdId = \"11111111-2222-3333-4444-555555555555\" AND NOT status IN [\"Previously Owned\", \"Deleted\"]",
            MeilisearchService.BuildFilter(household, ItemOwnership.Active));
        Assert.Equal("householdId = \"11111111-2222-3333-4444-555555555555\" AND status = \"Previously Owned\"",
            MeilisearchService.BuildFilter(household, ItemOwnership.PreviouslyOwned));
    }
}
