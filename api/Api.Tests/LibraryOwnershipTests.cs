using CollectionsUltimate.Api.Security;
using CollectionsUltimate.Domain;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

public class LibraryOwnershipTests
{
    private static readonly Guid Mine = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Theirs = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid LibraryGuid = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static Library LibraryOf(Guid householdId) => new()
    {
        Id = new LibraryId(LibraryGuid),
        HouseholdId = new HouseholdId(householdId),
        Name = "Study",
    };

    [Fact]
    public void No_library_named_is_allowed()
        => Assert.True(LibraryOwnership.Allows(null, null, Mine));

    [Fact]
    public void A_library_of_the_same_household_is_allowed()
        => Assert.True(LibraryOwnership.Allows(LibraryOf(Mine), LibraryGuid, Mine));

    [Fact]
    public void Another_households_library_is_refused()
        => Assert.False(LibraryOwnership.Allows(LibraryOf(Theirs), LibraryGuid, Mine));

    [Fact]
    public void A_library_that_does_not_exist_is_refused()
        => Assert.False(LibraryOwnership.Allows(null, LibraryGuid, Mine));
}
