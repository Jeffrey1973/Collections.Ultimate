namespace CollectionsUltimate.Application.Abstractions;

/// <summary>
/// The order the library list shows books in. The list loads a page at a time, so the sort
/// happens on the server: sorting one page on the phone would only sort the books loaded so far.
/// </summary>
public enum ItemSort
{
    /// <summary>Newest first, by the date the book was acquired (or added).</summary>
    Recent = 0,
    /// <summary>A to Z by title, ignoring a leading "The", "A" or "An".</summary>
    Title = 1,
    /// <summary>A to Z by the first author; books with no author come last.</summary>
    Author = 2,
    /// <summary>By shelf, in the household's shelf order, then title; books on no shelf come last.</summary>
    Shelf = 3,
}

public static class ItemSortParser
{
    /// <summary>Reads the sort query value: "title", "author", "shelf"; anything else = Recent.</summary>
    public static ItemSort Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "title" => ItemSort.Title,
        "author" => ItemSort.Author,
        "shelf" or "location" => ItemSort.Shelf,
        _ => ItemSort.Recent,
    };
}
