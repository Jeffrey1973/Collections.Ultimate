using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using CollectionsUltimate.Api.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

/// <summary>Runs the request limit, crash handler and crash reports on a test server.</summary>
public class ApiProtectionTests : IAsyncLifetime
{
    private const int PerUser = 3;
    private const int PerAddress = 2;
    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private readonly ListLogger _log = new();

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(_log);
        builder.Services.AddAuthentication(TestAuth.Scheme)
            .AddScheme<AuthenticationSchemeOptions, TestAuth>(TestAuth.Scheme, _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddApiProtection(o =>
        {
            o.PerUserPerMinute = PerUser;
            o.PerAddressPerMinute = PerAddress;
        });

        _app = builder.Build();
        _app.UseApiErrorHandling();
        _app.UseAuthentication();
        _app.UseApiRateLimiting();
        _app.UseAuthorization();
        _app.MapGet("/api/ping", () => "pong");
        _app.MapGet("/api/boom", (Func<string>)(() => throw new InvalidOperationException("secret detail")));
        _app.MapGet("/health", () => "ok");
        _app.MapGet("/uploads/cover.jpg", () => "image");
        _app.MapClientErrorReports();
        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private Task<HttpResponseMessage> Get(string path, string? sub = null, string? forwardedFor = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (sub is not null) request.Headers.Add(TestAuth.Header, sub);
        if (forwardedFor is not null) request.Headers.Add("X-Forwarded-For", forwardedFor);
        return _client.SendAsync(request);
    }

    [Fact]
    public async Task A_signed_in_person_is_limited_with_a_plain_message()
    {
        for (var i = 0; i < PerUser; i++)
            Assert.Equal(HttpStatusCode.OK, (await Get("/api/ping", "reader")).StatusCode);

        var refused = await Get("/api/ping", "reader");
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Contains("wait a minute", await refused.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Each_person_has_their_own_limit()
    {
        for (var i = 0; i < PerUser; i++) await Get("/api/ping", "first");
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Get("/api/ping", "first")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Get("/api/ping", "second")).StatusCode);
    }

    [Fact]
    public async Task Signed_out_requests_are_limited_by_their_forwarded_address()
    {
        for (var i = 0; i < PerAddress; i++)
            Assert.Equal(HttpStatusCode.OK, (await Get("/api/ping", forwardedFor: "203.0.113.5")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Get("/api/ping", forwardedFor: "203.0.113.5")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Get("/api/ping", forwardedFor: "203.0.113.9")).StatusCode);
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/uploads/cover.jpg")]
    public async Task Health_checks_and_cover_images_are_never_limited(string path)
    {
        for (var i = 0; i < PerAddress + 3; i++)
            Assert.Equal(HttpStatusCode.OK, (await Get(path, forwardedFor: "203.0.113.7")).StatusCode);
    }

    [Fact]
    public async Task A_crash_returns_a_plain_message_with_a_reference_that_is_in_the_log()
    {
        var response = await Get("/api/boom", "reader");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("secret detail", body);
        var reference = (await response.Content.ReadFromJsonAsync<CrashBody>())!.Reference;
        Assert.False(string.IsNullOrEmpty(reference));
        Assert.Contains(_log.Lines, l => l.Contains(reference) && l.Contains("/api/boom"));
    }

    [Fact]
    public async Task A_web_app_crash_report_is_written_to_the_log_on_one_line()
    {
        var response = await _client.PostAsJsonAsync("/api/client-errors", new
        {
            message = "Cannot read properties of undefined\nFAKE LOG LINE",
            stack = "at AddBookPage\nat App",
            path = "/add-book",
            kind = "render"
        });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var line = Assert.Single(_log.Lines, l => l.Contains("Web app error"));
        Assert.Contains("/add-book", line);
        Assert.Contains("Cannot read properties of undefined FAKE LOG LINE", line);
        Assert.Contains("\n    at App", line);
    }

    [Fact]
    public async Task An_oversized_crash_report_is_refused()
    {
        var content = new StringContent(new string('x', ClientErrorEndpoints.MaxBodyBytes + 1), Encoding.UTF8, "application/json");
        var response = await _client.PostAsync("/api/client-errors", content);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task An_oversized_crash_report_without_a_length_is_refused()
    {
        var content = new UnknownLengthContent(new string('x', ClientErrorEndpoints.MaxBodyBytes + 1));
        var response = await _client.PostAsync("/api/client-errors", content);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.DoesNotContain(_log.Lines, l => l.Contains("Web app error"));
    }

    [Fact]
    public async Task Reading_stops_at_the_limit()
    {
        using var small = new MemoryStream(Encoding.UTF8.GetBytes("{}"));
        Assert.Equal(2, (await ClientErrorEndpoints.ReadLimitedAsync(small, 10, default))!.Length);

        using var large = new MemoryStream(new byte[11]);
        Assert.Null(await ClientErrorEndpoints.ReadLimitedAsync(large, 10, default));

        using var exact = new MemoryStream(new byte[10]);
        Assert.Equal(10, (await ClientErrorEndpoints.ReadLimitedAsync(exact, 10, default))!.Length);
    }

    /// <summary>Sends a body the way a chunked request does, with no Content-Length.</summary>
    private sealed class UnknownLengthContent(string text) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(Encoding.UTF8.GetBytes(text)).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Fact]
    public void Keys_follow_the_signed_in_person_then_the_address()
    {
        var signedIn = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "abc")], "t")) };
        signedIn.Request.Path = "/api/items";
        Assert.Equal("user:abc", ApiRateLimitKeys.For(signedIn));

        var signedOut = new DefaultHttpContext();
        signedOut.Request.Path = "/proxy";
        signedOut.Connection.RemoteIpAddress = IPAddress.Parse("198.51.100.4");
        Assert.Equal("address:198.51.100.4", ApiRateLimitKeys.For(signedOut));

        var page = new DefaultHttpContext();
        page.Request.Path = "/library";
        Assert.Null(ApiRateLimitKeys.For(page));
    }

    private sealed record CrashBody(string Error, string Reference);

    private sealed class TestAuth(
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
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
        }
    }

    /// <summary>Keeps every log line written, so tests can look for them.</summary>
    private sealed class ListLogger : ILoggerProvider, ILogger
    {
        private readonly List<string> _lines = new();
        public IReadOnlyList<string> Lines { get { lock (_lines) return _lines.ToList(); } }
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            lock (_lines) _lines.Add(formatter(state, exception));
        }
        public void Dispose() { }
    }
}
