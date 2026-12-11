using CollectionsUltimate.Application.Abstractions;
using CollectionsUltimate.Domain;

namespace CollectionsUltimate.Api.Security;

/// <summary>
/// A book may only be put into a library of the household that owns it. Without this
/// check a request could name another household's library by its id.
/// </summary>
public static class LibraryOwnership
{
    public const string NotInHouseholdMessage = "That library isn't part of this household.";

    /// <summary>True when no library is named, or the named one belongs to the household.</summary>
    public static bool Allows(Library? library, Guid? requestedLibraryId, Guid householdId)
        => requestedLibraryId is null
           || (library is not null && library.Id.Value == requestedLibraryId.Value && library.HouseholdId.Value == householdId);

    public static async Task<bool> AllowsAsync(ILibraryRepository repo, Guid? requestedLibraryId, Guid householdId, CancellationToken ct)
    {
        if (requestedLibraryId is null) return true;
        var library = await repo.GetByIdAsync(new LibraryId(requestedLibraryId.Value), ct);
        return Allows(library, requestedLibraryId, householdId);
    }
}
