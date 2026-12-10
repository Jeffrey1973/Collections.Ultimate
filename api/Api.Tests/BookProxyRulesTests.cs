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
}
