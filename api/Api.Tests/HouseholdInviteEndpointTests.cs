using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using CollectionsUltimate.Api.Invites;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

/// <summary>Runs the real invite endpoints with the database replaced by a fake.</summary>
public class HouseholdInviteEndpointTests : IAsyncLifetime
{
    private static readonly Guid Household = Guid.NewGuid();
    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly Guid Daniel = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeStore _store = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _store.Accounts["auth0|owner"] = Owner;
        _store.Accounts["auth0|daniel"] = Daniel;

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication(TestAuth.Scheme)
            .AddScheme<AuthenticationSchemeOptions, TestAuth>(TestAuth.Scheme, _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IHouseholdInviteStore>(_store);
        builder.Services.AddSingleton<TimeProvider>(new FixedClock(Now));

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapHouseholdInvites();
        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private Task<HttpResponseMessage> Send(HttpMethod method, string url, string? sub, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body);
        if (sub is not null) request.Headers.Add(TestAuth.Header, sub);
        return _client.SendAsync(request);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r)
        => (await r.Content.ReadFromJsonAsync<JsonElement>());

    private async Task<string> CreateLink(string role = "Member")
    {
        var r = await Send(HttpMethod.Post, $"/api/households/{Household}/invites", "auth0|owner", new { role });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await Json(r)).GetProperty("token").GetString()!;
    }

    [Fact]
    public async Task Signed_out_requests_get_401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Post, $"/api/households/{Household}/invites", null, new { role = "Member" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(HttpMethod.Post, $"/api/invites/{InviteToken.Create()}/accept", null)).StatusCode);
        Assert.Empty(_store.Invites);
    }

    [Fact]
    public async Task Creating_a_link_stores_only_the_hash_with_a_seven_day_expiry()
    {
        var token = await CreateLink("readonly");

        var stored = Assert.Single(_store.Invites);
        Assert.Equal(InviteToken.Hash(token), stored.TokenHash);
        Assert.NotEqual(token, stored.TokenHash);
        Assert.Equal("ReadOnly", stored.Role);
        Assert.Equal(Owner, stored.InvitedBy);
        Assert.Equal(Now.AddDays(7), stored.Expires);
    }

    [Theory]
    [InlineData("Owner")]
    [InlineData("Admin")]
    public async Task Links_cannot_give_ownership_or_unknown_roles(string role)
    {
        var r = await Send(HttpMethod.Post, $"/api/households/{Household}/invites", "auth0|owner", new { role });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Empty(_store.Invites);
    }

    [Fact]
    public async Task Preview_shows_the_household_and_status()
    {
        var token = await CreateLink();
        var r = await Send(HttpMethod.Get, $"/api/invites/{token}", "auth0|daniel");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await Json(r);
        Assert.Equal("Tibbetts Library", body.GetProperty("householdName").GetString());
        Assert.Equal("open", body.GetProperty("status").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, $"/api/invites/{InviteToken.Create()}", "auth0|daniel")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/api/invites/not-a-token", "auth0|daniel")).StatusCode);
    }

    [Fact]
    public async Task Accepting_joins_once_and_a_second_use_is_refused()
    {
        var token = await CreateLink();

        var first = await Send(HttpMethod.Post, $"/api/invites/{token}/accept", "auth0|daniel");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("joined", (await Json(first)).GetProperty("status").GetString());
        Assert.Equal((InviteToken.Hash(token), Daniel), Assert.Single(_store.Accepts));

        _store.NextOutcome = InviteAcceptOutcome.Used;
        var second = await Send(HttpMethod.Post, $"/api/invites/{token}/accept", "auth0|someone-new");
        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode); // no account yet

        _store.Accounts["auth0|someone-new"] = Guid.NewGuid();
        second = await Send(HttpMethod.Post, $"/api/invites/{token}/accept", "auth0|someone-new");
        Assert.Equal(HttpStatusCode.Gone, second.StatusCode);
        Assert.Equal("used", (await Json(second)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Cancelling_an_unknown_link_is_404()
    {
        var r = await Send(HttpMethod.Delete, $"/api/households/{Household}/invites/{Guid.NewGuid()}", "auth0|owner");
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    private sealed record StoredInvite(Guid Id, Guid Household, Guid InvitedBy, string Role, string TokenHash, DateTimeOffset Expires);

    private sealed class FakeStore : IHouseholdInviteStore
    {
        public Dictionary<string, Guid> Accounts { get; } = [];
        public List<StoredInvite> Invites { get; } = [];
        public List<(string Hash, Guid Account)> Accepts { get; } = [];
        public InviteAcceptOutcome NextOutcome { get; set; } = InviteAcceptOutcome.Joined;

        public Task<Guid?> FindAccountIdAsync(string auth0Sub, CancellationToken ct)
            => Task.FromResult<Guid?>(Accounts.TryGetValue(auth0Sub, out var id) ? id : null);

        public Task<Guid> CreateAsync(Guid householdId, Guid invitedBy, string role, string tokenHash, DateTimeOffset expiresUtc, CancellationToken ct)
        {
            var invite = new StoredInvite(Guid.NewGuid(), householdId, invitedBy, role, tokenHash, expiresUtc);
            Invites.Add(invite);
            return Task.FromResult(invite.Id);
        }

        public Task<IReadOnlyList<PendingInvite>> ListPendingAsync(Guid householdId, DateTimeOffset now, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<PendingInvite>>([]);

        public Task<bool> CancelAsync(Guid householdId, Guid inviteId, CancellationToken ct)
            => Task.FromResult(Invites.RemoveAll(i => i.Id == inviteId && i.Household == householdId) > 0);

        public Task<InvitePreview?> PreviewAsync(string tokenHash, CancellationToken ct)
        {
            var i = Invites.FirstOrDefault(x => x.TokenHash == tokenHash);
            return Task.FromResult(i is null ? null : new InvitePreview(i.Household, "Tibbetts Library", i.Role, "Jeff", i.Expires, false));
        }

        public Task<InviteAcceptResult> AcceptAsync(string tokenHash, Guid accountId, DateTimeOffset now, CancellationToken ct)
        {
            Accepts.Add((tokenHash, accountId));
            return Task.FromResult(new InviteAcceptResult(NextOutcome, Household, "Member"));
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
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
