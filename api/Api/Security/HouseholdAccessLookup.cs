using CollectionsUltimate.Application.Abstractions;
using CollectionsUltimate.Domain;

namespace CollectionsUltimate.Api.Security;

/// <summary>Production lookup backed by the SQL repositories.</summary>
public sealed class HouseholdAccessLookup(
    IAccountRepository accounts,
    IAccountHouseholdRepository memberships,
    ILibraryRepository libraries,
    ILibraryItemRepository items,
    IImportRepository imports) : IHouseholdAccessLookup
{
    public async Task<Guid?> GetAccountIdAsync(string auth0Sub, CancellationToken ct)
        => (await accounts.GetByAuth0SubAsync(auth0Sub, ct))?.Id.Value;

    public async Task<string?> GetRoleAsync(Guid accountId, Guid householdId, CancellationToken ct)
    {
        var list = await memberships.ListHouseholdsAsync(new AccountId(accountId), ct);
        return list.FirstOrDefault(m => m.HouseholdId.Value == householdId)?.Role;
    }

    public async Task<Guid?> GetLibraryHouseholdIdAsync(Guid libraryId, CancellationToken ct)
        => (await libraries.GetByIdAsync(new LibraryId(libraryId), ct))?.HouseholdId.Value;

    public async Task<Guid?> GetItemHouseholdIdAsync(Guid itemId, CancellationToken ct)
        => (await items.GetByIdAsync(new ItemId(itemId), ct))?.OwnerHouseholdId.Value;

    public async Task<Guid?> GetImportBatchHouseholdIdAsync(Guid batchId, CancellationToken ct)
        => (await imports.GetBatchAsync(new ImportBatchId(batchId), ct))?.HouseholdId.Value;
}
