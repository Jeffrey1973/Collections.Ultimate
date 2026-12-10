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
}
