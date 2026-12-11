using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace CollectionsUltimate.Api.Proxy;

public sealed class BookProxyOptions
{
    /// <summary>Outbound lookups each signed-in user may make per minute.</summary>
    public int PermitsPerMinute { get; set; } = 600;

    /// <summary>Largest upstream response the proxy will pass back.</summary>
    public long MaxResponseBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>How long to wait for a book site.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>Redirects followed, each to an allowed host only.</summary>
    public int MaxRedirects { get; set; } = 3;
}

/// <summary>Per-user limit on outbound book lookups.</summary>
public sealed class BookProxyRateLimiter : IDisposable
{
    public PartitionedRateLimiter<string> Limiter { get; }

    public BookProxyRateLimiter(IOptions<BookProxyOptions> options)
    {
        var permits = Math.Max(1, options.Value.PermitsPerMinute);
        Limiter = PartitionedRateLimiter.Create<string, string>(user =>
            RateLimitPartition.GetSlidingWindowLimiter(user, _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = permits,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueLimit = 0,
                AutoReplenishment = true
            }));
    }

    public void Dispose() => Limiter.Dispose();
}

public static class BookProxyEndpoints
{
    public const string HttpClientName = "book-proxy";

    public static IServiceCollection AddBookProxy(this IServiceCollection services, Action<BookProxyOptions>? configure = null)
    {
        var builder = services.AddOptions<BookProxyOptions>();
        if (configure is not null) builder.Configure(configure);
        services.AddOptions<BookApiKeys>();

        services.AddSingleton<BookProxyRateLimiter>();
        services.AddHttpClient(HttpClientName, (sp, client) =>
            {
                var o = sp.GetRequiredService<IOptions<BookProxyOptions>>().Value;
                client.Timeout = o.Timeout;
                client.MaxResponseContentBufferSize = o.MaxResponseBytes;
            })
            .ConfigurePrimaryHttpMessageHandler(() => CreatePrimaryHandler());
        return services;
    }

    /// <summary>
    /// The pooled handler every proxied request shares. Redirects are followed by hand below,
    /// so they can't leave the allowed hosts, and cookies are off so one user's upstream
    /// session is never sent with another user's request.
    /// </summary>
    public static HttpClientHandler CreatePrimaryHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false
    };

    /// <summary>
    /// GET /proxy?url=... — lets the web app reach book sites that block browser requests.
    /// Signed-in users only, exact allowed hosts only, and a per-user rate limit.
    /// </summary>
    public static IEndpointRouteBuilder MapBookProxy(this IEndpointRouteBuilder app)
    {
        app.MapGet("/proxy", async (
            HttpContext ctx,
            IHttpClientFactory clients,
            BookProxyRateLimiter limiter,
            IOptions<BookProxyOptions> options,
            IOptions<BookApiKeys> keys,
            CancellationToken ct) =>
        {
            var targetUrl = ctx.Request.Query["url"].FirstOrDefault();
            if (string.IsNullOrWhiteSpace(targetUrl))
                return Results.BadRequest(new { error = "Missing url parameter" });

            if (!BookProxyRules.IsAllowed(targetUrl, out var uri))
                return Results.BadRequest(new { error = "URL not in allowlist" });

            var user = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? ctx.User.FindFirstValue("sub")
                    ?? "unknown";

            var client = clients.CreateClient(HttpClientName);
            try
            {
                var current = uri!;
                for (var hop = 0; ; hop++)
                {
                    // Every outbound request, redirects included, uses one of the user's permits.
                    using var lease = await limiter.Limiter.AcquireAsync(user, 1, ct);
                    if (!lease.IsAcquired)
                    {
                        if (lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                            ctx.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
                        return Results.Json(new { error = "Too many lookups. Try again in a minute." }, statusCode: 429);
                    }

                    // The server adds the site's key here, so keys never ship in the web app.
                    var (outbound, header) = BookProxyRules.WithServerKey(current, keys.Value);
                    using var request = new HttpRequestMessage(HttpMethod.Get, outbound);
                    if (header is { } h)
                        request.Headers.TryAddWithoutValidation(h.Key, h.Value);

                    using var response = await client.SendAsync(request, ct);
                    var status = (int)response.StatusCode;

                    if (status is >= 300 and < 400 && response.Headers.Location is { } location)
                    {
                        var next = location.IsAbsoluteUri ? location : new Uri(current, location);
                        if (hop >= options.Value.MaxRedirects || !BookProxyRules.IsAllowed(next.ToString(), out var allowedNext))
                            return Results.Json(new { error = "Book site redirected outside the allowlist" }, statusCode: 502);
                        current = allowedNext!;
                        continue;
                    }

                    var content = BookProxyRules.RedactServerKey(
                        await response.Content.ReadAsStringAsync(ct), current, keys.Value);
                    var contentType = response.Content.Headers.ContentType?.MediaType ?? "application/json";
                    return Results.Content(content, contentType, System.Text.Encoding.UTF8, status);
                }
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                return Results.Json(new { error = "Book site timed out" }, statusCode: 504);
            }
            catch (HttpRequestException)
            {
                return Results.Json(new { error = "Book site could not be reached" }, statusCode: 502);
            }
        }).RequireAuthorization();

        return app;
    }
}
