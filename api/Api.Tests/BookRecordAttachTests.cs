using CollectionsUltimate.Api.Security;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

/// <summary>Who may link an existing book record onto their household's shelf.</summary>
public class BookRecordAttachTests
{
    private static readonly Guid Member = Guid.NewGuid();
    private static readonly Guid Viewer = Guid.NewGuid();
    private static readonly Guid Outsider = Guid.NewGuid();
    private static readonly Guid Household = Guid.NewGuid();
    private static readonly Guid OtherHousehold = Guid.NewGuid();
    private static readonly Guid Work = Guid.NewGuid();      // on Household's shelf
    private static readonly Guid NewWork = Guid.NewGuid();   // on nobody's shelf yet
    private static readonly Guid Edition = Guid.NewGuid();

    private static readonly Lookup Fake = new();

    private static Task<BookRecordAttachOutcome> Check(Guid caller, Guid work, Guid? edition = null, Guid? editionWork = null)
        => BookRecordAttach.CheckAsync(Fake, caller, work, edition, editionWork, default);

    [Fact]
    public async Task Member_of_a_household_that_holds_the_book_can_link_it()
        => Assert.Equal(BookRecordAttachOutcome.Allowed, await Check(Member, Work));

    [Fact]
    public async Task Outsider_cannot_link_another_households_book()
        => Assert.Equal(BookRecordAttachOutcome.Forbidden, await Check(Outsider, Work));

    [Fact]
    public async Task ReadOnly_member_cannot_link_it_to_get_write_access()
        => Assert.Equal(BookRecordAttachOutcome.Forbidden, await Check(Viewer, Work));

    [Fact]
    public async Task A_book_on_nobodys_shelf_can_be_linked()
        => Assert.Equal(BookRecordAttachOutcome.Allowed, await Check(Outsider, NewWork));

    [Fact]
    public async Task Edition_must_belong_to_the_book()
    {
        Assert.Equal(BookRecordAttachOutcome.Allowed, await Check(Member, Work, Edition, Work));
        Assert.Equal(BookRecordAttachOutcome.EditionNotOfWork, await Check(Outsider, NewWork, Edition, Work));
        Assert.Equal(BookRecordAttachOutcome.EditionNotOfWork, await Check(Member, Work, Edition, null));
    }

    private sealed class Lookup : IHouseholdAccessLookup
    {
        private readonly Dictionary<(Guid, Guid), string> _roles = new()
        {
            [(Member, Household)] = "Member",
            [(Viewer, Household)] = "ReadOnly",
            [(Outsider, OtherHousehold)] = "Owner",
        };

        public Task<string?> GetRoleAsync(Guid accountId, Guid householdId, CancellationToken ct)
            => Task.FromResult(_roles.TryGetValue((accountId, householdId), out var r) ? r : null);

        public Task<IReadOnlyList<Guid>> GetWorkHouseholdIdsAsync(Guid workId, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<Guid>>(workId == Work ? [Household] : []);

        public Task<Guid?> GetAccountIdAsync(string auth0Sub, CancellationToken ct) => throw new NotSupportedException();
        public Task<Guid?> GetLibraryHouseholdIdAsync(Guid libraryId, CancellationToken ct) => throw new NotSupportedException();
        public Task<Guid?> GetItemHouseholdIdAsync(Guid itemId, CancellationToken ct) => throw new NotSupportedException();
        public Task<Guid?> GetImportBatchHouseholdIdAsync(Guid batchId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<Guid>> GetEditionHouseholdIdsAsync(Guid editionId, CancellationToken ct) => throw new NotSupportedException();
    }
}
