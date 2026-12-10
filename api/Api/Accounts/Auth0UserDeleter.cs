using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace CollectionsUltimate.Api.Accounts;

/// <summary>
/// Settings for an Auth0 machine-to-machine application that is allowed the
/// Management API permission delete:users. Domain falls back to Auth0:Domain.
/// </summary>
public sealed class Auth0ManagementOptions
{
    public const string SectionName = "Auth0Management";

    public string? Domain { get; set; }
    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Domain) &&
        !string.IsNullOrWhiteSpace(ClientId) &&
        !string.IsNullOrWhiteSpace(ClientSecret);
}

public interface IAuth0UserDeleter
{
    /// <summary>Deletes the Auth0 user. Returns true when the user is gone (deleted now or already missing).</summary>
    Task<bool> DeleteUserAsync(string auth0Sub, CancellationToken ct);
}

public sealed class Auth0UserDeleter(
    IHttpClientFactory httpClients,
    IOptions<Auth0ManagementOptions> options,
    ILogger<Auth0UserDeleter> logger) : IAuth0UserDeleter
{
    public const string HttpClientName = "auth0-management";

    public async Task<bool> DeleteUserAsync(string auth0Sub, CancellationToken ct)
    {
        var settings = options.Value;
        if (!settings.IsConfigured)
        {
            logger.LogWarning("Auth0Management is not configured, so the Auth0 user for a deleted account was not removed.");
            return false;
        }

        var baseUri = new Uri($"https://{settings.Domain!.Trim().TrimEnd('/')}/");
        var client = httpClients.CreateClient(HttpClientName);

        try
        {
            using var tokenResponse = await client.PostAsJsonAsync(new Uri(baseUri, "oauth/token"), new
            {
                grant_type = "client_credentials",
                client_id = settings.ClientId,
                client_secret = settings.ClientSecret,
                audience = new Uri(baseUri, "api/v2/").ToString(),
            }, ct);

            if (!tokenResponse.IsSuccessStatusCode)
            {
                logger.LogError("Auth0 token request failed with {Status}.", (int)tokenResponse.StatusCode);
                return false;
            }

            var token = await tokenResponse.Content.ReadFromJsonAsync<TokenResponse>(ct);
            if (string.IsNullOrEmpty(token?.AccessToken))
            {
                logger.LogError("Auth0 token response had no access token.");
                return false;
            }

            using var request = new HttpRequestMessage(HttpMethod.Delete,
                new Uri(baseUri, "api/v2/users/" + Uri.EscapeDataString(auth0Sub)));
            request.Headers.Authorization = new("Bearer", token.AccessToken);

            using var deleteResponse = await client.SendAsync(request, ct);
            if (deleteResponse.IsSuccessStatusCode || deleteResponse.StatusCode == System.Net.HttpStatusCode.NotFound)
                return true;

            logger.LogError("Auth0 user delete failed with {Status}.", (int)deleteResponse.StatusCode);
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogError(ex, "Auth0 user delete could not reach Auth0.");
            return false;
        }
    }

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string? AccessToken);
}
