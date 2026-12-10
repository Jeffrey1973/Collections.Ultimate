using CollectionsUltimate.Domain;

namespace CollectionsUltimate.Application.Abstractions;

public interface ILibraryItemRepository
{
    Task CreateAsync(LibraryItem item, CancellationToken ct);
    Task<LibraryItem?> GetByIdAsync(ItemId id, CancellationToken ct);
    Task<ItemFullResponse?> GetFullByIdAsync(ItemId id, CancellationToken ct);
    Task<bool> DeleteAsync(ItemId id, CancellationToken ct);
    /// <summary>Deletes the item only when the given household owns it.</summary>
    Task<bool> DeleteFromHouseholdAsync(ItemId id, HouseholdId householdId, CancellationToken ct);
    Task<bool> UpdateCustomCoverUrlAsync(ItemId id, string? url, CancellationToken ct);
}
