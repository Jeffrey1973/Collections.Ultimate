namespace CollectionsUltimate.Api.Proxy;

/// <summary>
/// Which addresses the book-lookup proxy may call. Kept free of I/O so it can be unit tested.
/// </summary>
public static class BookProxyRules
{
    /// <summary>
    /// Exact hosts the web app sends through /proxy. A host must match one of these exactly;
    /// look-alikes such as "evil-loc.gov" or "loc.gov.example.com" are refused.
    /// </summary>
    public static readonly IReadOnlySet<string> AllowedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "www.loc.gov",           // Library of Congress search
        "www.librarything.com",  // LibraryThing work lookup
        "api.trove.nla.gov.au",  // Trove (National Library of Australia)
        "api.europeana.eu",      // Europeana
        "api.dp.la",             // Digital Public Library of America
        "archive.org",           // Internet Archive search
        "www.worldcat.org",      // WorldCat
        "xisbn.worldcat.org",    // WorldCat xISBN
    };

    /// <summary>True when <paramref name="url"/> is an http(s) address on an allowed host.</summary>
    public static bool IsAllowed(string? url, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var parsed))
            return false;

        if (parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp)
            return false;
        if (!string.IsNullOrEmpty(parsed.UserInfo) || !parsed.IsDefaultPort)
            return false;
        if (!AllowedHosts.Contains(parsed.IdnHost))
            return false;

        uri = parsed;
        return true;
    }
}
