namespace CollectionsUltimate.Api.Security;

/// <summary>
/// The data the household access check needs. A small interface so the check can be tested
/// without a database.
/// </summary>
public interface IHouseholdAccessLookup
{
    /// <summary>The account for an Auth0 subject, or null when none exists.</summary>
    Task<Guid?> GetAccountIdAsync(string auth0Sub, CancellationToken ct);

    /// <summary>The caller's role in a household, or null when they are not a member.</summary>
    Task<string?> GetRoleAsync(Guid accountId, Guid householdId, CancellationToken ct);

    /// <summary>The household that owns a library, or null when the library doesn't exist.</summary>
    Task<Guid?> GetLibraryHouseholdIdAsync(Guid libraryId, CancellationToken ct);

    /// <summary>The household that owns an item, or null when the item doesn't exist.</summary>
    Task<Guid?> GetItemHouseholdIdAsync(Guid itemId, CancellationToken ct);

    /// <summary>The household an import batch belongs to, or null when it doesn't exist.</summary>
    Task<Guid?> GetImportBatchHouseholdIdAsync(Guid batchId, CancellationToken ct);

    /// <summary>
    /// The households with a library item of this work. Book records have no household of their
    /// own, so they belong to the households whose shelves hold them. Empty when none do.
    /// </summary>
    Task<IReadOnlyList<Guid>> GetWorkHouseholdIdsAsync(Guid workId, CancellationToken ct);

    /// <summary>The households with a library item of this edition, or of its work. Empty when none do.</summary>
    Task<IReadOnlyList<Guid>> GetEditionHouseholdIdsAsync(Guid editionId, CancellationToken ct);
}
