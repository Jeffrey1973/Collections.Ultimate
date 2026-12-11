using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace CollectionsUltimate.Api.Security;

public sealed class ApiRateLimitOptions
{
    /// <summary>Requests a signed-in person may make per minute (a big import stays well under this).</summary>
    public int PerUserPerMinute { get; set; } = 1200;

    /// <summary>Requests per minute from one network address when not signed in.</summary>
    public int PerAddressPerMinute { get; set; } = 120;
}

/// <summary>Which bucket a request counts against, or null for requests that are never limited.</summary>
public static class ApiRateLimitKeys
{
    public static string? For(HttpContext context)
    {
        // Only the API and the book proxy are limited. Cover images, the app itself and
        // load-balancer probes (/health) are never turned away.
        var path = context.Request.Path;
        if (!path.StartsWithSegments("/api") && !path.StartsWithSegments("/proxy")) return null;

        var sub = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.User.FindFirstValue("sub");
        if (!string.IsNullOrEmpty(sub)) return "user:" + sub;

        return "address:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
    }
}

/// <summary>
/// Keeps one person or address from flooding the server, and turns a server crash into a
/// plain message with a reference that matches a line in the server log.
/// </summary>
public static class ApiProtection
{
    public const string TooManyRequestsMessage = "You're going a little fast. Please wait a minute and try again.";

    public static IServiceCollection AddApiProtection(this IServiceCollection services, Action<ApiRateLimitOptions>? configure = null)
    {
        var options = services.AddOptions<ApiRateLimitOptions>();
        if (configure is not null) options.Configure(configure);

        // Production runs behind Caddy, the only way in (docker-compose.prod.yml publishes no
        // API port), and Caddy sets X-Forwarded-For to the real client address. Take that one hop.
        services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            o.ForwardLimit = 1;
            o.KnownNetworks.Clear();
            o.KnownProxies.Clear();
        });

        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var key = ApiRateLimitKeys.For(context);
                if (key is null) return RateLimitPartition.GetNoLimiter("unlimited");

                var limits = context.RequestServices.GetRequiredService<IOptions<ApiRateLimitOptions>>().Value;
                var permits = key.StartsWith("user:", StringComparison.Ordinal) ? limits.PerUserPerMinute : limits.PerAddressPerMinute;
                return RateLimitPartition.GetSlidingWindowLimiter(key, _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, permits),
                    Window = TimeSpan.FromMinutes(1),
                    SegmentsPerWindow = 6,
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
            });
            limiter.OnRejected = async (rejected, ct) =>
            {
                if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    rejected.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
                await rejected.HttpContext.Response.WriteAsJsonAsync(new { error = TooManyRequestsMessage }, ct);
            };
        });
        return services;
    }

    /// <summary>Call first in the pipeline: real client addresses, then the crash handler.</summary>
    public static WebApplication UseApiErrorHandling(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
        {
            var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
            var reference = Guid.NewGuid().ToString("N")[..8];
            context.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger("ServerError")
                .LogError(error, "Server error {Reference} on {Method} {Path}", reference, context.Request.Method, context.Request.Path);

            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await context.Response.WriteAsJsonAsync(new
            {
                error = $"Something went wrong on our side. If it keeps happening, contact support and mention reference {reference}.",
                reference
            });
        }));
        return app;
    }

    /// <summary>Call after UseAuthentication, so signed-in people get their own limit.</summary>
    public static WebApplication UseApiRateLimiting(this WebApplication app)
    {
        app.UseRateLimiter();
        return app;
    }
}
