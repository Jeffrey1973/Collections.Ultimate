using System.Security.Claims;
using System.Text.Json;

namespace CollectionsUltimate.Api.Security;

/// <summary>What the web app sends when a page crashes in someone's browser.</summary>
public sealed record ClientErrorReport(string? Message, string? Stack, string? Path, string? Kind);

/// <summary>
/// Puts web app crashes into the server log (search it for "Web app error"), so a crash a
/// user hits doesn't go unnoticed. Open to signed-out pages too; the global rate limit applies.
/// </summary>
public static class ClientErrorEndpoints
{
    public const int MaxBodyBytes = 16 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapClientErrorReports(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/client-errors", async (HttpContext http, ILoggerFactory loggers) =>
        {
            if (http.Request.ContentLength is > MaxBodyBytes)
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

            // Count the bytes actually read too: a chunked request has no Content-Length
            var body = await ReadLimitedAsync(http.Request.Body, MaxBodyBytes, http.RequestAborted);
            if (body is null)
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

            ClientErrorReport? report;
            try
            {
                report = JsonSerializer.Deserialize<ClientErrorReport>(body, JsonOptions);
            }
            catch (Exception) when (!http.RequestAborted.IsCancellationRequested)
            {
                return Results.BadRequest(new { error = "That error report couldn't be read." });
            }
            if (report is null) return Results.BadRequest(new { error = "That error report couldn't be read." });

            var user = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? http.User.FindFirstValue("sub") ?? "signed out";
            loggers.CreateLogger("WebAppError").LogWarning(
                "Web app error ({Kind}) on {Path} for {User}: {Message}\n{Stack}",
                Clip(report.Kind, 40), Clip(report.Path, 200), user, Clip(report.Message, 500), Clip(report.Stack, 4000, keepLines: true));
            return Results.NoContent();
        }).AllowAnonymous();
        return app;
    }

    /// <summary>Reads at most <paramref name="limit"/> bytes, or returns null if the body is longer.</summary>
    public static async Task<byte[]?> ReadLimitedAsync(Stream body, int limit, CancellationToken cancellationToken)
    {
        var buffer = new byte[limit + 1];
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await body.ReadAsync(buffer.AsMemory(total), cancellationToken);
            if (read == 0) break;
            total += read;
        }
        return total > limit ? null : buffer[..total];
    }

    /// <summary>
    /// Shortens text. Line breaks are removed, or for a stack kept but indented, so the
    /// report can't make up log lines of its own.
    /// </summary>
    public static string Clip(string? value, int max, bool keepLines = false)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var text = (value.Length > max ? value[..max] + "…" : value).Replace("\r", "");
        return keepLines ? "    " + text.Replace("\n", "\n    ") : text.Replace('\n', ' ');
    }
}
