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
        "www.googleapis.com",    // Google Books (only under /books/v1/, see AllowedPathPrefixes)
        "api2.isbndb.com",       // ISBNdb
    };

    /// <summary>
    /// Hosts that serve more than book data, limited to the book part of their site.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> AllowedPathPrefixes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["www.googleapis.com"] = "/books/v1/",
        };

    /// <summary>How each keyed book site takes its key. Keys live in server settings only.</summary>
    private static readonly IReadOnlyDictionary<string, (Func<BookApiKeys, string?> Key, string? QueryName, string? HeaderName)> KeyPlacement =
        new Dictionary<string, (Func<BookApiKeys, string?>, string?, string?)>(StringComparer.OrdinalIgnoreCase)
        {
            ["www.googleapis.com"] = (k => k.GoogleBooks, "key", null),
            ["api2.isbndb.com"] = (k => k.Isbndb, null, "Authorization"),
            ["www.librarything.com"] = (k => k.LibraryThing, "apikey", null),
            ["api.trove.nla.gov.au"] = (k => k.Trove, "key", null),
            ["api.europeana.eu"] = (k => k.Europeana, "wskey", null),
            ["api.dp.la"] = (k => k.Dpla, "api_key", null),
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
        // Sites that get a server key are only called over https, so the key never travels in
        // plain text. Redirect hops go through this check too.
        if (KeyPlacement.ContainsKey(parsed.IdnHost) && parsed.Scheme != Uri.UriSchemeHttps)
            return false;
        if (AllowedPathPrefixes.TryGetValue(parsed.IdnHost, out var prefix)
            && !parsed.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal))
            return false;

        uri = parsed;
        return true;
    }

    /// <summary>
    /// The request to send upstream for <paramref name="uri"/>: any key the caller put in the
    /// address is dropped, and the server's own key for that site, when one is set, is added
    /// as the site expects it (a query value or a header).
    /// </summary>
    public static (Uri Uri, KeyValuePair<string, string>? Header) WithServerKey(Uri uri, BookApiKeys keys)
    {
        if (!KeyPlacement.TryGetValue(uri.IdnHost, out var placement))
            return (uri, null);

        var key = placement.Key(keys);
        if (placement.HeaderName is not null)
            return (uri, string.IsNullOrWhiteSpace(key) ? null : new(placement.HeaderName, key));

        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);
        var rebuilt = new Microsoft.AspNetCore.Http.Extensions.QueryBuilder();
        foreach (var (name, values) in query)
        {
            if (string.Equals(name, placement.QueryName, StringComparison.OrdinalIgnoreCase))
                continue;
            foreach (var value in values)
                rebuilt.Add(name, value ?? string.Empty);
        }
        if (!string.IsNullOrWhiteSpace(key))
            rebuilt.Add(placement.QueryName!, key);

        var builder = new UriBuilder(uri) { Query = rebuilt.ToQueryString().Value?.TrimStart('?') ?? string.Empty };
        return (builder.Uri, null);
    }

    /// <summary>
    /// Removes the server's key for <paramref name="uri"/>'s site from a response body. Some sites
    /// echo the key back (Europeana returns it in an "apikey" field), and the body goes to the browser.
    /// </summary>
    public static string RedactServerKey(string body, Uri uri, BookApiKeys keys)
    {
        if (string.IsNullOrEmpty(body) || !KeyPlacement.TryGetValue(uri.IdnHost, out var placement))
            return body;

        var key = placement.Key(keys);
        if (string.IsNullOrWhiteSpace(key))
            return body;

        // JSON can spell the key with escapes ("a+b\/c", "\u0061..."), so clean decoded string values first.
        var redacted = RedactJsonStrings(body, key) ?? body;
        redacted = redacted.Replace(key, string.Empty, StringComparison.Ordinal);
        var escaped = Uri.EscapeDataString(key);
        if (escaped != key)
            redacted = redacted.Replace(escaped, string.Empty, StringComparison.OrdinalIgnoreCase);
        return redacted;
    }

    /// <summary>The body with the key removed from every JSON string value, or null when it isn't JSON or holds no key.</summary>
    private static string? RedactJsonStrings(string body, string key)
    {
        var trimmed = body.TrimStart();
        if (trimmed.Length == 0 || (trimmed[0] != '{' && trimmed[0] != '['))
            return null;

        System.Text.Json.Nodes.JsonNode? root;
        try { root = System.Text.Json.Nodes.JsonNode.Parse(body); }
        catch (System.Text.Json.JsonException) { return null; }
        if (root is null)
            return null;

        var changed = false;
        root = Clean(root);
        return changed
            ? root!.ToJsonString(new System.Text.Json.JsonSerializerOptions
            {
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            })
            : null;

        System.Text.Json.Nodes.JsonNode? Clean(System.Text.Json.Nodes.JsonNode? node)
        {
            switch (node)
            {
                case System.Text.Json.Nodes.JsonObject obj:
                    foreach (var name in obj.Select(p => p.Key).ToList())
                    {
                        var child = obj[name];
                        var cleaned = Clean(child);
                        if (!ReferenceEquals(cleaned, child))
                            obj[name] = cleaned; // only replaced values; a node can't be re-added to its own parent
                    }
                    return obj;
                case System.Text.Json.Nodes.JsonArray arr:
                    for (var i = 0; i < arr.Count; i++)
                    {
                        var child = arr[i];
                        var cleaned = Clean(child);
                        if (!ReferenceEquals(cleaned, child))
                            arr[i] = cleaned;
                    }
                    return arr;
                case System.Text.Json.Nodes.JsonValue value
                    when value.TryGetValue<string>(out var text) && text.Contains(key, StringComparison.Ordinal):
                    changed = true;
                    return System.Text.Json.Nodes.JsonValue.Create(text.Replace(key, string.Empty, StringComparison.Ordinal));
                default:
                    return node;
            }
        }
    }
}

/// <summary>
/// Book site keys, read from the BookApiKeys settings section (for example the
/// BookApiKeys__GoogleBooks environment variable). They never reach the browser.
/// </summary>
public sealed class BookApiKeys
{
    public const string SectionName = "BookApiKeys";

    public string? GoogleBooks { get; set; }
    public string? Isbndb { get; set; }
    public string? LibraryThing { get; set; }
    public string? Trove { get; set; }
    public string? Europeana { get; set; }
    public string? Dpla { get; set; }
}
