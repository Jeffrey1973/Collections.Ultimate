using System.Net;
using System.Text;
using CollectionsUltimate.Api.Accounts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

public class Auth0UserDeleterTests
{
    private static (Auth0UserDeleter Deleter, FakeAuth0 Auth0) Create(Auth0ManagementOptions options)
    {
        var fake = new FakeAuth0();
        var services = new ServiceCollection();
        services.AddHttpClient(Auth0UserDeleter.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => fake);
        var provider = services.BuildServiceProvider();
        var deleter = new Auth0UserDeleter(
            provider.GetRequiredService<IHttpClientFactory>(),
            Options.Create(options),
            NullLogger<Auth0UserDeleter>.Instance);
        return (deleter, fake);
    }

    private static Auth0ManagementOptions Configured() => new()
    {
        Domain = "tenant.us.auth0.com",
        ClientId = "m2m-id",
        ClientSecret = "m2m-secret",
    };

    [Fact]
    public async Task Gets_a_management_token_then_deletes_the_user()
    {
        var (deleter, auth0) = Create(Configured());

        Assert.True(await deleter.DeleteUserAsync("google-oauth2|123", CancellationToken.None));

        Assert.Equal(2, auth0.Requests.Count);
        var token = auth0.Requests[0];
        Assert.Equal(HttpMethod.Post, token.Method);
        Assert.Equal("https://tenant.us.auth0.com/oauth/token", token.Uri);
        Assert.Contains("\"grant_type\":\"client_credentials\"", token.Body);
        Assert.Contains("\"audience\":\"https://tenant.us.auth0.com/api/v2/\"", token.Body);

        var delete = auth0.Requests[1];
        Assert.Equal(HttpMethod.Delete, delete.Method);
        Assert.Equal("https://tenant.us.auth0.com/api/v2/users/google-oauth2%7C123", delete.Uri);
        Assert.Equal("Bearer mgmt-token", delete.Authorization);
    }

    [Fact]
    public async Task A_user_already_gone_counts_as_removed()
    {
        var (deleter, auth0) = Create(Configured());
        auth0.DeleteStatus = HttpStatusCode.NotFound;
        Assert.True(await deleter.DeleteUserAsync("auth0|gone", CancellationToken.None));
    }

    [Fact]
    public async Task A_refused_token_returns_false_without_trying_to_delete()
    {
        var (deleter, auth0) = Create(Configured());
        auth0.TokenStatus = HttpStatusCode.Unauthorized;
        Assert.False(await deleter.DeleteUserAsync("auth0|x", CancellationToken.None));
        Assert.Single(auth0.Requests);
    }

    [Fact]
    public async Task A_failed_delete_returns_false()
    {
        var (deleter, auth0) = Create(Configured());
        auth0.DeleteStatus = HttpStatusCode.Forbidden;
        Assert.False(await deleter.DeleteUserAsync("auth0|x", CancellationToken.None));
    }

    [Fact]
    public async Task Without_settings_nothing_is_called()
    {
        var (deleter, auth0) = Create(new Auth0ManagementOptions { Domain = "tenant.us.auth0.com" });
        Assert.False(await deleter.DeleteUserAsync("auth0|x", CancellationToken.None));
        Assert.Empty(auth0.Requests);
    }

    private sealed class FakeAuth0 : HttpMessageHandler
    {
        public record Seen(HttpMethod Method, string Uri, string Body, string? Authorization);

        public List<Seen> Requests { get; } = [];
        public HttpStatusCode TokenStatus { get; set; } = HttpStatusCode.OK;
        public HttpStatusCode DeleteStatus { get; set; } = HttpStatusCode.NoContent;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new Seen(request.Method, request.RequestUri!.AbsoluteUri, body, request.Headers.Authorization?.ToString()));

            if (request.RequestUri!.AbsolutePath == "/oauth/token")
            {
                return new HttpResponseMessage(TokenStatus)
                {
                    Content = new StringContent("{\"access_token\":\"mgmt-token\",\"token_type\":\"Bearer\"}", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(DeleteStatus);
        }
    }
}
