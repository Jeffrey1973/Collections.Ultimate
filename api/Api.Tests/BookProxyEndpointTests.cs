using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using CollectionsUltimate.Api.Proxy;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

/// <summary>
/// Runs the real /proxy endpoint on a test server. Book sites are replaced by a fake
/// handler, so no test reaches the internet.
/// </summary>
public class BookProxyEndpointTests : IAsyncLifetime
{
    private const int Limit = 3;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private readonly FakeBookSites _sites = new();

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication(ProxyTestAuthHandler.Scheme)
            .AddScheme<AuthenticationSchemeOptions, ProxyTestAuthHandler>(ProxyTestAuthHandler.Scheme, _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddBookProxy(o => o.PermitsPerMinute = Limit);
        builder.Services.Configure<BookApiKeys>(k =>
        {
            k.Isbndb = "server-isbndb-key";
            k.Trove = "server-trove-key";
        });
        builder.Services.AddHttpClient(BookProxyEndpoints.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => _sites);

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapBookProxy();
        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private Task<HttpResponseMessage> Get(string target, string? sub = "reader", string extraQuery = "")
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/proxy?url={Uri.EscapeDataString(target)}{extraQuery}");
        if (sub is not null)
            request.Headers.Add(ProxyTestAuthHandler.Header, sub);
        return _client.SendAsync(request);
    }

    [Fact]
    public async Task Signed_out_request_gets_401()
    {
        var response = await Get("https://www.loc.gov/ok", sub: null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_sites.Requests);
    }

    [Theory]
    [InlineData("https://evil-loc.gov/x")]
    [InlineData("https://www.loc.gov.example.com/x")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    public async Task Hosts_off_the_list_are_refused_without_calling_out(string target)
    {
        var response = await Get(target);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_sites.Requests);
    }

    [Fact]
    public async Task Allowed_host_is_fetched_and_no_key_is_forwarded()
    {
        var response = await Get("https://www.loc.gov/ok", extraQuery: "&apiKey=secret");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("{\"ok\":true}", await response.Content.ReadAsStringAsync());

        var sent = Assert.Single(_sites.Requests);
        Assert.Null(sent.Headers.Authorization);
        Assert.False(sent.Headers.Contains("Authorization"));
    }

    [Fact]
    public async Task Redirect_off_the_list_is_not_followed()
    {
        var response = await Get("https://www.loc.gov/redirect-out");
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.DoesNotContain(_sites.Requests, r => r.RequestUri!.Host == "evil.example.com");
    }

    [Fact]
    public async Task Redirect_within_the_list_is_followed()
    {
        var response = await Get("https://www.loc.gov/redirect-in");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, _sites.Requests.Count);
    }

    [Fact]
    public async Task Each_user_is_rate_limited_separately()
    {
        for (var i = 0; i < Limit; i++)
            Assert.Equal(HttpStatusCode.OK, (await Get("https://www.loc.gov/ok", sub: "busy")).StatusCode);

        var limited = await Get("https://www.loc.gov/ok", sub: "busy");
        Assert.Equal((HttpStatusCode)429, limited.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Get("https://www.loc.gov/ok", sub: "someone-else")).StatusCode);
    }

    [Fact]
    public async Task Each_redirect_hop_uses_a_permit()
    {
        // redirect-in makes two outbound requests, so it uses two of the three permits.
        Assert.Equal(HttpStatusCode.OK, (await Get("https://www.loc.gov/redirect-in", sub: "hopper")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Get("https://www.loc.gov/ok", sub: "hopper")).StatusCode);
        Assert.Equal((HttpStatusCode)429, (await Get("https://www.loc.gov/ok", sub: "hopper")).StatusCode);
    }

    [Fact]
    public void Pooled_handler_shares_no_cookies_and_follows_no_redirects()
    {
        using var handler = BookProxyEndpoints.CreatePrimaryHandler();
        Assert.False(handler.UseCookies);
        Assert.False(handler.AllowAutoRedirect);
    }

    [Fact]
    public async Task Refused_hosts_do_not_use_up_the_limit()
    {
        for (var i = 0; i < Limit + 2; i++)
            await Get("https://not-a-book-site.example.com/", sub: "importer");

        Assert.Equal(HttpStatusCode.OK, (await Get("https://www.loc.gov/ok", sub: "importer")).StatusCode);
    }

    [Fact]
    public async Task Unreachable_site_gets_502()
    {
        var response = await Get("https://archive.org/down");
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task Server_adds_the_isbndb_key_as_a_header()
    {
        var response = await Get("https://api2.isbndb.com/ok", sub: "isbn-reader");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var sent = Assert.Single(_sites.Requests);
        Assert.Equal("server-isbndb-key", string.Join("", sent.Headers.GetValues("Authorization")));
    }

    [Fact]
    public async Task Server_key_replaces_any_key_in_the_address()
    {
        var response = await Get("https://api.trove.nla.gov.au/ok?q=isbn:123&key=from-browser", sub: "trove-reader");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var query = Assert.Single(_sites.Requests).RequestUri!.Query;
        Assert.Contains("key=server-trove-key", query);
        Assert.DoesNotContain("from-browser", query);
        Assert.Contains("q=isbn", query);
    }

    [Fact]
    public async Task Key_echoed_by_a_site_never_reaches_the_browser()
    {
        var response = await Get("https://api.trove.nla.gov.au/echo-key?q=isbn:1", sub: "echo-reader");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("apikey", body);
        Assert.DoesNotContain("server-trove-key", body);
    }

    [Fact]
    public async Task Keyed_site_is_never_called_over_plain_http()
    {
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Get("http://api2.isbndb.com/ok", sub: "plain-reader")).StatusCode);
        Assert.Empty(_sites.Requests);

        // A redirect from https down to http is refused before the key is sent again.
        Assert.Equal(HttpStatusCode.BadGateway,
            (await Get("https://api2.isbndb.com/redirect-plain", sub: "plain-reader")).StatusCode);
        Assert.Single(_sites.Requests);
    }

    [Fact]
    public async Task Only_the_books_part_of_googleapis_is_reachable()
    {
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Get("https://www.googleapis.com/drive/v3/files", sub: "google-reader")).StatusCode);
        Assert.Empty(_sites.Requests);
    }

    [Fact]
    public async Task Post_is_no_longer_proxied()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/proxy?url={Uri.EscapeDataString("https://www.loc.gov/ok")}");
        request.Headers.Add(ProxyTestAuthHandler.Header, "reader");
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Empty(_sites.Requests);
    }

    /// <summary>Stands in for the book sites.</summary>
    private sealed class FakeBookSites : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Requests) Requests.Add(request);
            var path = request.RequestUri!.AbsolutePath;

            HttpResponseMessage response = path switch
            {
                "/ok" => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"ok\":true}", System.Text.Encoding.UTF8, "application/json")
                },
                "/redirect-out" => Redirect("https://evil.example.com/steal"),
                "/redirect-in" => Redirect("https://www.loc.gov/ok"),
                "/redirect-plain" => Redirect("http://api2.isbndb.com/ok"),
                "/echo-key" => new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    // Like Europeana, which sends the key back in its answer.
                    Content = new StringContent(
                        $"{{\"apikey\":\"{System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query)["key"]}\",\"error\":\"bad key\"}}",
                        System.Text.Encoding.UTF8, "application/json")
                },
                "/down" => throw new HttpRequestException("unreachable"),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
            return Task.FromResult(response);
        }

        private static HttpResponseMessage Redirect(string to)
        {
            var r = new HttpResponseMessage(HttpStatusCode.Found);
            r.Headers.Location = new Uri(to);
            return r;
        }
    }

    /// <summary>Signs a request in as the Auth0 subject given in the X-Test-Sub header.</summary>
    private sealed class ProxyTestAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string Scheme = "Test";
        public const string Header = "X-Test-Sub";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(Header, out var sub) || string.IsNullOrEmpty(sub))
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new ClaimsIdentity([new Claim("sub", sub.ToString())], Scheme);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
        }
    }
}
