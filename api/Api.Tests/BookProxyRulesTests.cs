using CollectionsUltimate.Api.Proxy;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

public class BookProxyRulesTests
{
    [Theory]
    [InlineData("https://www.loc.gov/search/?q=9780140449136&fo=json")]
    [InlineData("http://www.worldcat.org/webservices/catalog/content/isbn/9780140449136")]
    [InlineData("https://archive.org/advancedsearch.php?q=isbn:9780140449136&output=json")]
    [InlineData("https://API.DP.LA/v2/items?q=x")]
    public void Allows_exact_hosts_the_app_uses(string url)
    {
        Assert.True(BookProxyRules.IsAllowed(url, out var uri));
        Assert.NotNull(uri);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("https://evil-loc.gov/x")]               // passed the old EndsWith check
    [InlineData("https://www.loc.gov.example.com/x")]     // look-alike suffix
    [InlineData("https://loc.gov/x")]                     // not the exact host the app uses
    [InlineData("https://googleapis.com.example.com/")]
    [InlineData("ftp://archive.org/file")]
    [InlineData("file:///etc/passwd")]
    [InlineData("https://user:pass@www.loc.gov/x")]
    [InlineData("https://www.loc.gov:8443/x")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://localhost:5259/api/households")]
    [InlineData("http://api2.isbndb.com/book/123")]       // keyed sites: https only
    [InlineData("http://api.europeana.eu/record/v2/search.json?query=x")]
    [InlineData("http://www.googleapis.com/books/v1/volumes?q=x")]
    [InlineData("http://www.librarything.com/services/rest/1.1/")]
    [InlineData("http://api.trove.nla.gov.au/v3/result?q=x")]
    [InlineData("http://api.dp.la/v2/items?q=x")]
    public void Refuses_everything_else(string? url)
    {
        Assert.False(BookProxyRules.IsAllowed(url, out var uri));
        Assert.Null(uri);
    }

    [Theory]
    [InlineData("https://www.googleapis.com/books/v1/volumes?q=isbn:9780316769488", true)]
    [InlineData("https://www.googleapis.com/drive/v3/files", false)]
    [InlineData("https://www.googleapis.com/books/../drive/v3/files", false)]
    [InlineData("https://api2.isbndb.com/book/9780316769488", true)]
    public void Google_is_limited_to_books(string url, bool allowed)
        => Assert.Equal(allowed, BookProxyRules.IsAllowed(url, out _));

    [Fact]
    public void Query_key_is_replaced_with_the_server_key()
    {
        var keys = new BookApiKeys { Dpla = "server" };
        var (uri, header) = BookProxyRules.WithServerKey(
            new Uri("https://api.dp.la/v2/items?sourceResource.identifier=123&api_key=browser"), keys);

        Assert.Null(header);
        Assert.Contains("api_key=server", uri.Query);
        Assert.DoesNotContain("browser", uri.Query);
        Assert.Contains("sourceResource.identifier=123", uri.Query);
    }

    [Fact]
    public void Browser_key_is_dropped_when_the_server_has_none()
    {
        var (uri, _) = BookProxyRules.WithServerKey(
            new Uri("https://api.europeana.eu/record/v2/search.json?wskey=browser&query=isbn:1"), new BookApiKeys());

        Assert.DoesNotContain("wskey", uri.Query);
        Assert.Contains("query=isbn", uri.Query);
    }

    [Fact]
    public void Header_key_sites_get_a_header_and_an_unchanged_address()
    {
        var original = new Uri("https://api2.isbndb.com/book/123");
        var (uri, header) = BookProxyRules.WithServerKey(original, new BookApiKeys { Isbndb = "server" });

        Assert.Equal(original, uri);
        Assert.Equal(new KeyValuePair<string, string>("Authorization", "server"), header);
    }

    [Fact]
    public void Sites_without_keys_are_left_alone()
    {
        var original = new Uri("https://www.loc.gov/search/?q=isbn:1&fo=json");
        var (uri, header) = BookProxyRules.WithServerKey(original, new BookApiKeys { GoogleBooks = "g" });

        Assert.Equal(original, uri);
        Assert.Null(header);
    }

    [Fact]
    public void Echoed_key_is_removed_from_the_response()
    {
        const string body = """{"apikey":"server-eu","items":[{"title":"Dune"}]}""";
        var cleaned = BookProxyRules.RedactServerKey(
            body, new Uri("https://api.europeana.eu/record/v2/search.json?query=x"), new BookApiKeys { Europeana = "server-eu" });

        Assert.DoesNotContain("server-eu", cleaned);
        Assert.Contains("\"title\":\"Dune\"", cleaned);
    }

    [Fact]
    public void Escaped_key_is_removed_too()
    {
        var cleaned = BookProxyRules.RedactServerKey(
            "see https://api.dp.la/v2/items?api_key=a%2Bb%2Fc", new Uri("https://api.dp.la/v2/items"), new BookApiKeys { Dpla = "a+b/c" });

        Assert.DoesNotContain("a%2Bb%2Fc", cleaned);
    }

    [Theory]
    [InlineData("""{"apikey":"a+b\/c"}""")]                 // JSON escapes the slash
    [InlineData("""{"apikey":"\u0061\u002Bb/c","n":[1,"x a+b/c"]}""")]  // unicode escapes, nested
    public void Json_escaped_key_is_removed(string body)
    {
        var cleaned = BookProxyRules.RedactServerKey(
            body, new Uri("https://api.europeana.eu/x"), new BookApiKeys { Europeana = "a+b/c" });

        var parsed = System.Text.Json.Nodes.JsonNode.Parse(cleaned)!;
        Assert.DoesNotContain("a+b/c", parsed.ToJsonString(new System.Text.Json.JsonSerializerOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
        Assert.Equal("", (string?)parsed["apikey"]);
    }

    [Fact]
    public void Responses_from_sites_without_keys_are_unchanged()
    {
        const string body = """{"apikey":"server-eu"}""";
        Assert.Equal(body, BookProxyRules.RedactServerKey(
            body, new Uri("https://www.loc.gov/search/"), new BookApiKeys { Europeana = "server-eu" }));
        Assert.Equal(body, BookProxyRules.RedactServerKey(
            body, new Uri("https://api.europeana.eu/x"), new BookApiKeys()));
    }
}
