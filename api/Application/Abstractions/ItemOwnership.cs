namespace CollectionsUltimate.Application.Abstractions;

/// <summary>
/// Which books a list shows by ownership. The library page pages through books, so this split
/// happens on the server: filtering a page on the phone would leave pages short and counts wrong.
/// </summary>
public enum ItemOwnership
{
    /// <summary>Every book, whatever its status.</summary>
    Any = 0,
    /// <summary>Books still in the collection: any status except Previously Owned and Deleted.</summary>
    Active = 1,
    /// <summary>Only books marked Previously Owned.</summary>
    PreviouslyOwned = 2,
}

public static class ItemOwnershipParser
{
    /// <summary>Reads the ownership query value: "active", "previous" (or "previouslyOwned"), anything else = Any.</summary>
    public static ItemOwnership Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "active" => ItemOwnership.Active,
        "previous" or "previouslyowned" => ItemOwnership.PreviouslyOwned,
        _ => ItemOwnership.Any,
    };
}
