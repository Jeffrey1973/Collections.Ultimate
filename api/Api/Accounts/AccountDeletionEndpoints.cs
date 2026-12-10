using System.Security.Claims;
using CollectionsUltimate.Application.Abstractions;

namespace CollectionsUltimate.Api.Accounts;

public sealed record DeleteAccountRequest(string? Confirmation);

public static class AccountDeletionEndpoints
{
    /// <summary>The word the app sends to show the person confirmed.</summary>
    public const string ConfirmationWord = "DELETE";

    public static IServiceCollection AddAccountDeletion(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<Auth0ManagementOptions>()
            .Bind(configuration.GetSection(Auth0ManagementOptions.SectionName))
            .PostConfigure(o =>
            {
                if (string.IsNullOrWhiteSpace(o.Domain))
                    o.Domain = configuration["Auth0:Domain"];
            });
        services.AddHttpClient(Auth0UserDeleter.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddScoped<IAuth0UserDeleter, Auth0UserDeleter>();
        services.AddScoped<IAccountDeletionStore, AccountDeletionStore>();
        return services;
    }

    /// <summary>
    /// POST /api/me/delete — deletes the signed-in person's own account, their books and covers,
    /// households where they are the only member, and their Auth0 sign-in.
    /// </summary>
    public static IEndpointRouteBuilder MapAccountDeletion(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/me/delete", async (
            HttpContext http,
            DeleteAccountRequest? request,
            IAccountDeletionStore store,
            IAuth0UserDeleter auth0,
            IBlobStorageService blobs,
            IMeilisearchService search,
            ILoggerFactory loggers,
            CancellationToken ct) =>
        {
            if (!string.Equals(request?.Confirmation, ConfirmationWord, StringComparison.Ordinal))
                return Results.BadRequest(new { message = $"Send confirmation \"{ConfirmationWord}\" to delete your account." });

            var sub = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? http.User.FindFirstValue("sub");
            if (string.IsNullOrEmpty(sub)) return Results.Unauthorized();

            var logger = loggers.CreateLogger("AccountDeletion");
            var accountId = await store.FindAccountIdAsync(sub, ct);
            var householdsDeleted = 0;
            var booksDeleted = 0;

            if (accountId is Guid id)
            {
                var result = await store.DeleteAccountAsync(id, ct);
                householdsDeleted = result.HouseholdsDeleted;
                booksDeleted = result.ItemIds.Count;

                // The database is the record; files and the search index are cleaned up best effort.
                foreach (var url in result.CoverUrls)
                {
                    var path = CoverStoragePath.FromUrl(url);
                    if (path is null) continue;
                    try { await blobs.DeleteAsync(path, CancellationToken.None); }
                    catch (Exception ex) { logger.LogWarning(ex, "Could not delete cover {Path}.", path); }
                }

                foreach (var itemId in result.ItemIds)
                {
                    try { await search.RemoveItemAsync(itemId, CancellationToken.None); }
                    catch (Exception ex) { logger.LogWarning(ex, "Could not remove item {ItemId} from search.", itemId); }
                }
            }

            var signInRemoved = await auth0.DeleteUserAsync(sub, CancellationToken.None);

            return Results.Ok(new
            {
                deleted = true,
                householdsDeleted,
                booksDeleted,
                signInRemoved,
            });
        }).RequireAuthorization();

        return app;
    }
}
