namespace CollectionsUltimate.Api.Accounts;

/// <summary>
/// Turns a cover URL back into the storage path it was uploaded under.
/// Uploads are always "covers/{editionId}/{file}" or "item-covers/{itemId}/{file}", so the
/// last three segments of the URL path are the storage path, whether the URL is a local
/// "/uploads/..." path or an Azure blob URL. Anything else (for example a Google Books or
/// Open Library link) is not ours and gives null.
/// </summary>
public static class CoverStoragePath
{
    private static readonly string[] Prefixes = ["covers", "item-covers"];

    public static string? FromUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;

        string path;
        if (Uri.TryCreate(url, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https")
            path = absolute.AbsolutePath;
        else if (url.StartsWith('/'))
            path = url.Split('?', '#')[0];
        else
            return null;

        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 3) return null;

        var tail = segments[^3..];
        if (!Prefixes.Contains(tail[0], StringComparer.Ordinal)) return null;
        if (!Guid.TryParse(tail[1], out _)) return null;
        if (tail[2] is "." or ".." || tail[2].Contains('\\')) return null;

        return string.Join('/', tail);
    }
}
