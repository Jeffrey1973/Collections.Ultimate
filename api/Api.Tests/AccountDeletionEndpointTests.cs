using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using CollectionsUltimate.Api.Accounts;
using CollectionsUltimate.Application.Abstractions;
using CollectionsUltimate.Domain;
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
/// Runs the real POST /api/me/delete endpoint with the database, file storage, search index
/// and Auth0 replaced by fakes.
/// </summary>
public class AccountDeletionEndpointTests : IAsyncLifetime
{
    private static readonly Guid Alice = Guid.NewGuid();
    private static readonly Guid Item1 = Guid.NewGuid();
    private static readonly Guid Item2 = Guid.NewGuid();
    private static readonly string OurCover = $"/uploads/covers/{Guid.NewGuid()}/front.jpg";
    private const string ExternalCover = "https://covers.openlibrary.org/b/isbn/9780140449136-L.jpg";

    private readonly FakeStore _store = new();
    private readonly FakeAuth0 _auth0 = new();
    private readonly FakeBlobs _blobs = new();
    private readonly FakeSearch _search = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _store.Accounts["auth0|alice"] = Alice;
        _store.Result = new AccountDeletionResult(1, [Item1, Item2], [OurCover, ExternalCover]);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication(TestAuth.Scheme)
            .AddScheme<AuthenticationSchemeOptions, TestAuth>(TestAuth.Scheme, _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IAccountDeletionStore>(_store);
        builder.Services.AddSingleton<IAuth0UserDeleter>(_auth0);
        builder.Services.AddSingleton<IBlobStorageService>(_blobs);
        builder.Services.AddSingleton<IMeilisearchService>(_search);

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapAccountDeletion();
        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private Task<HttpResponseMessage> Delete(string? sub, string? confirmation = "DELETE")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/me/delete")
        {
            Content = JsonContent.Create(new { confirmation }),
        };
        if (sub is not null) request.Headers.Add(TestAuth.Header, sub);
        return _client.SendAsync(request);
    }

    [Fact]
    public async Task Signed_out_request_gets_401_and_deletes_nothing()
    {
        var response = await Delete(sub: null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_store.Deleted);
        Assert.Empty(_auth0.Deleted);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("delete")]
    [InlineData("yes")]
    public async Task Without_the_confirmation_word_nothing_is_deleted(string? confirmation)
    {
        var response = await Delete("auth0|alice", confirmation);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_store.Deleted);
        Assert.Empty(_auth0.Deleted);
    }

    [Fact]
    public async Task Deletes_only_the_callers_own_account_and_sign_in()
    {
        var response = await Delete("auth0|alice");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.Equal(new[] { Alice }, _store.Deleted);
        Assert.Equal(new[] { "auth0|alice" }, _auth0.Deleted);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("deleted").GetBoolean());
        Assert.Equal(1, body.GetProperty("householdsDeleted").GetInt32());
        Assert.Equal(2, body.GetProperty("booksDeleted").GetInt32());
        Assert.True(body.GetProperty("signInRemoved").GetBoolean());
    }

    [Fact]
    public async Task Removes_our_cover_files_and_search_entries_but_not_outside_links()
    {
        await Delete("auth0|alice");

        Assert.Equal(new[] { CoverStoragePath.FromUrl(OurCover)! }, _blobs.Deleted);
        Assert.Equal(new[] { Item1, Item2 }, _search.Removed);
    }

    [Fact]
    public async Task Cleanup_failures_do_not_stop_the_sign_in_removal()
    {
        _blobs.Throw = true;
        _search.Throw = true;

        var response = await Delete("auth0|alice");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new[] { "auth0|alice" }, _auth0.Deleted);
    }

    [Fact]
    public async Task A_sign_in_with_no_account_row_still_has_its_sign_in_removed()
    {
        var response = await Delete("auth0|nobody");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(_store.Deleted);
        Assert.Equal(new[] { "auth0|nobody" }, _auth0.Deleted);
    }

    [Fact]
    public async Task Reports_when_the_sign_in_could_not_be_removed()
    {
        _auth0.Succeeds = false;

        var response = await Delete("auth0|alice");

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(body.GetProperty("signInRemoved").GetBoolean());
        Assert.Equal(new[] { Alice }, _store.Deleted);
    }

    private sealed class FakeStore : IAccountDeletionStore
    {
        public Dictionary<string, Guid> Accounts { get; } = [];
        public List<Guid> Deleted { get; } = [];
        public AccountDeletionResult Result { get; set; } = new(0, [], []);

        public Task<Guid?> FindAccountIdAsync(string auth0Sub, CancellationToken ct)
            => Task.FromResult(Accounts.TryGetValue(auth0Sub, out var id) ? id : (Guid?)null);

        public Task<AccountDeletionResult> DeleteAccountAsync(Guid accountId, CancellationToken ct)
        {
            Deleted.Add(accountId);
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeAuth0 : IAuth0UserDeleter
    {
        public List<string> Deleted { get; } = [];
        public bool Succeeds { get; set; } = true;

        public Task<bool> DeleteUserAsync(string auth0Sub, CancellationToken ct)
        {
            Deleted.Add(auth0Sub);
            return Task.FromResult(Succeeds);
        }
    }

    private sealed class FakeBlobs : IBlobStorageService
    {
        public List<string> Deleted { get; } = [];
        public bool Throw { get; set; }

        public Task<string> UploadAsync(string path, Stream content, string contentType, CancellationToken ct)
            => throw new NotSupportedException();

        public Task<bool> DeleteAsync(string path, CancellationToken ct)
        {
            if (Throw) throw new IOException("storage down");
            Deleted.Add(path);
            return Task.FromResult(true);
        }

        public string GetPublicUrl(string path) => "/uploads/" + path;
    }

    private sealed class FakeSearch : IMeilisearchService
    {
        public List<Guid> Removed { get; } = [];
        public bool Throw { get; set; }

        public Task RemoveItemAsync(Guid itemId, CancellationToken ct)
        {
            if (Throw) throw new HttpRequestException("search down");
            Removed.Add(itemId);
            return Task.CompletedTask;
        }

        public Task IndexItemAsync(Guid householdId, ItemSearchResult item, CancellationToken ct) => Task.CompletedTask;
        public Task BulkIndexAsync(Guid householdId, IReadOnlyList<ItemSearchResult> items, CancellationToken ct) => Task.CompletedTask;
        public Task<MeilisearchSearchResult> SearchAsync(Guid householdId, string query, int take, int skip, CancellationToken ct,
            ItemOwnership ownership = ItemOwnership.Any)
            => Task.FromResult(new MeilisearchSearchResult(0, []));
        public Task<bool> IsHealthyAsync(CancellationToken ct) => Task.FromResult(true);
    }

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
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
        }
    }
}
