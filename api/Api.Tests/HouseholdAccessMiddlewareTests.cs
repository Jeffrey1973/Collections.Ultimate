using System.Net;
using System.Security.Claims;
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

/// <summary>
/// Runs the real middleware behind a test server, with endpoints that use the same route
/// patterns as Program.cs, so each test shows who gets through and who gets a 403.
/// </summary>
public class HouseholdAccessMiddlewareTests : IAsyncLifetime
{
    // Accounts (Auth0 subject -> account id)
    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly Guid Member = Guid.NewGuid();
    private static readonly Guid Viewer = Guid.NewGuid();   // ReadOnly
    private static readonly Guid Outsider = Guid.NewGuid(); // member of another household only

    private static readonly Guid Household = Guid.NewGuid();
    private static readonly Guid OtherHousehold = Guid.NewGuid();

    private static readonly Guid Library = Guid.NewGuid();
    private static readonly Guid Item = Guid.NewGuid();
    private static readonly Guid Batch = Guid.NewGuid();
    private static readonly Guid Work = Guid.NewGuid();         // on Household's shelf
    private static readonly Guid Edition = Guid.NewGuid();      // on Household's shelf
    private static readonly Guid SharedWork = Guid.NewGuid();   // on both households' shelves
    private static readonly Guid OrphanWork = Guid.NewGuid();   // on nobody's shelf

    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var lookup = new FakeLookup();
        lookup.Accounts["owner"] = Owner;
        lookup.Accounts["member"] = Member;
        lookup.Accounts["viewer"] = Viewer;
        lookup.Accounts["outsider"] = Outsider;
        lookup.Roles[(Owner, Household)] = "Owner";
        lookup.Roles[(Member, Household)] = "Member";
        lookup.Roles[(Viewer, Household)] = "ReadOnly";
        lookup.Roles[(Outsider, OtherHousehold)] = "Owner";
        lookup.Libraries[Library] = Household;
        lookup.Items[Item] = Household;
        lookup.Batches[Batch] = Household;
        lookup.Works[Work] = [Household];
        lookup.Works[SharedWork] = [Household, OtherHousehold];
        lookup.Editions[Edition] = [Household];

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication(TestAuthHandler.Scheme)
            .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.Scheme, _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IHouseholdAccessLookup>(lookup);

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.UseHouseholdAccess();

        string[] patterns =
        [
            "/api/households/{householdId:guid}",
            "/api/households/{householdId:guid}/items",
            "/api/households/{householdId:guid}/locations",
            "/api/households/{householdId:guid}/members",
            "/api/households/{householdId:guid}/members/{accountId:guid}",
            "/api/households/{householdId:guid}/works/{workId:guid}/tags",
            "/api/accounts/{accountId:guid}",
            "/api/accounts/{accountId:guid}/households",
            "/api/accounts/{accountId:guid}/households/{householdId:guid}",
            "/api/libraries/{libraryId:guid}",
            "/api/items/{itemId:guid}",
            "/api/imports/batches/{batchId:guid}",
            "/api/works/{workId:guid}",
            "/api/works/{workId:guid}/editions",
            "/api/editions/{editionId:guid}",
            "/api/editions/{editionId:guid}/cover",
            "/api/item-event-types",
        ];
        foreach (var p in patterns)
        {
            _app.MapMethods(p, ["GET", "POST", "PUT", "PATCH", "DELETE"], () => Results.Ok("reached"))
                .RequireAuthorization();
        }

        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private Task<HttpResponseMessage> Send(string method, string url, string? sub)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (sub is not null)
            request.Headers.Add(TestAuthHandler.Header, sub);
        return _client.SendAsync(request);
    }

    [Theory]
    [InlineData("GET", "items")]
    [InlineData("POST", "locations")]
    [InlineData("GET", "members")]
    public async Task Non_member_is_refused_household_routes(string method, string path)
    {
        var response = await Send(method, $"/api/households/{Household}/{path}", "outsider");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Non_member_cannot_delete_household()
    {
        var response = await Send("DELETE", $"/api/households/{Household}", "outsider");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Member_can_read_and_write_household_data()
    {
        Assert.Equal(HttpStatusCode.OK, (await Send("GET", $"/api/households/{Household}/items", "member")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send("POST", $"/api/households/{Household}/locations", "member")).StatusCode);
    }

    [Fact]
    public async Task ReadOnly_member_can_read_but_not_write()
    {
        Assert.Equal(HttpStatusCode.OK, (await Send("GET", $"/api/households/{Household}/items", "viewer")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("POST", $"/api/households/{Household}/locations", "viewer")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("DELETE", $"/api/items/{Item}", "viewer")).StatusCode);
    }

    [Fact]
    public async Task Only_owner_can_rename_delete_or_manage_members()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("DELETE", $"/api/households/{Household}", "member")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("PUT", $"/api/households/{Household}", "member")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("POST", $"/api/households/{Household}/members", "member")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("PATCH", $"/api/households/{Household}/members/{Viewer}", "member")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Send("PUT", $"/api/households/{Household}", "owner")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send("POST", $"/api/households/{Household}/members", "owner")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send("DELETE", $"/api/households/{Household}", "owner")).StatusCode);
    }

    [Fact]
    public async Task Member_can_leave_but_not_remove_others()
    {
        Assert.Equal(HttpStatusCode.OK, (await Send("DELETE", $"/api/households/{Household}/members/{Member}", "member")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("DELETE", $"/api/households/{Household}/members/{Viewer}", "member")).StatusCode);
    }

    [Fact]
    public async Task Cannot_claim_ownership_of_someone_elses_household()
    {
        var response = await Send("POST", $"/api/accounts/{Outsider}/households/{Household}", "outsider");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Account_routes_only_work_for_your_own_account()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("GET", $"/api/accounts/{Owner}", "outsider")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("GET", $"/api/accounts/{Owner}/households", "outsider")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send("GET", $"/api/accounts/{Outsider}", "outsider")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send("GET", $"/api/accounts/{Outsider}/households", "outsider")).StatusCode);
    }

    [Theory]
    [InlineData("/api/libraries/{0}", "library")]
    [InlineData("/api/items/{0}", "item")]
    [InlineData("/api/imports/batches/{0}", "batch")]
    public async Task Resources_are_checked_through_their_household(string template, string kind)
    {
        var id = kind switch { "library" => Library, "item" => Item, _ => Batch };
        var url = string.Format(template, id);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("GET", url, "outsider")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send("GET", url, "member")).StatusCode);
    }

    [Fact]
    public async Task Unknown_resource_reaches_the_endpoint_so_it_can_answer_not_found()
    {
        var response = await Send("GET", $"/api/items/{Guid.NewGuid()}", "outsider");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Signed_in_user_without_an_account_is_refused()
    {
        var response = await Send("GET", $"/api/households/{Household}/items", "nobody");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Signed_out_request_gets_401()
    {
        var response = await Send("GET", $"/api/households/{Household}/items", sub: null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Routes_outside_households_are_unchanged()
    {
        var response = await Send("GET", "/api/item-event-types", "outsider");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Book_records_are_only_for_households_that_hold_them()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("GET", $"/api/works/{Work}", "outsider")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("POST", $"/api/works/{Work}/editions", "outsider")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("POST", $"/api/editions/{Edition}/cover", "outsider")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("DELETE", $"/api/editions/{Edition}/cover", "outsider")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await Send("GET", $"/api/works/{Work}", "member")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send("POST", $"/api/editions/{Edition}/cover", "member")).StatusCode);
    }

    [Fact]
    public async Task ReadOnly_member_can_read_but_not_change_book_records()
    {
        Assert.Equal(HttpStatusCode.OK, (await Send("GET", $"/api/editions/{Edition}", "viewer")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("POST", $"/api/works/{Work}/editions", "viewer")).StatusCode);
    }

    [Fact]
    public async Task Book_on_two_households_shelves_is_open_to_both()
    {
        Assert.Equal(HttpStatusCode.OK, (await Send("GET", $"/api/works/{SharedWork}", "member")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send("POST", $"/api/works/{SharedWork}/editions", "outsider")).StatusCode);
    }

    [Fact]
    public async Task Book_on_nobodys_shelf_is_refused()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("GET", $"/api/works/{OrphanWork}", "member")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send("POST", $"/api/works/{OrphanWork}/editions", "member")).StatusCode);
    }

    [Fact]
    public async Task Household_route_naming_a_book_needs_that_book_on_the_households_shelf()
    {
        // Tagging your own household's book works.
        Assert.Equal(HttpStatusCode.OK,
            (await Send("POST", $"/api/households/{Household}/works/{Work}/tags", "member")).StatusCode);
        // An outsider can't tag another family's book through their own household.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Send("POST", $"/api/households/{OtherHousehold}/works/{Work}/tags", "outsider")).StatusCode);
        // A book both households hold can be tagged by either.
        Assert.Equal(HttpStatusCode.OK,
            (await Send("POST", $"/api/households/{OtherHousehold}/works/{SharedWork}/tags", "outsider")).StatusCode);
        // A book on nobody's shelf can't be tagged.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Send("POST", $"/api/households/{Household}/works/{OrphanWork}/tags", "member")).StatusCode);
        // ReadOnly members still can't write.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Send("POST", $"/api/households/{Household}/works/{Work}/tags", "viewer")).StatusCode);
    }

    [Fact]
    public async Task Outsider_gets_the_same_answer_whether_or_not_the_household_holds_the_book()
    {
        var held = await Send("POST", $"/api/households/{Household}/works/{Work}/tags", "outsider");
        var notHeld = await Send("POST", $"/api/households/{Household}/works/{OrphanWork}/tags", "outsider");

        Assert.Equal(HttpStatusCode.Forbidden, held.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, notHeld.StatusCode);
        Assert.Equal(await held.Content.ReadAsStringAsync(), await notHeld.Content.ReadAsStringAsync());
    }

    private sealed class FakeLookup : IHouseholdAccessLookup
    {
        public Dictionary<string, Guid> Accounts { get; } = new();
        public Dictionary<(Guid Account, Guid Household), string> Roles { get; } = new();
        public Dictionary<Guid, Guid> Libraries { get; } = new();
        public Dictionary<Guid, Guid> Items { get; } = new();
        public Dictionary<Guid, Guid> Batches { get; } = new();
        public Dictionary<Guid, List<Guid>> Works { get; } = new();
        public Dictionary<Guid, List<Guid>> Editions { get; } = new();

        public Task<Guid?> GetAccountIdAsync(string auth0Sub, CancellationToken ct)
            => Task.FromResult(Accounts.TryGetValue(auth0Sub, out var id) ? id : (Guid?)null);

        public Task<string?> GetRoleAsync(Guid accountId, Guid householdId, CancellationToken ct)
            => Task.FromResult(Roles.TryGetValue((accountId, householdId), out var role) ? role : null);

        public Task<Guid?> GetLibraryHouseholdIdAsync(Guid libraryId, CancellationToken ct)
            => Task.FromResult(Libraries.TryGetValue(libraryId, out var h) ? h : (Guid?)null);

        public Task<Guid?> GetItemHouseholdIdAsync(Guid itemId, CancellationToken ct)
            => Task.FromResult(Items.TryGetValue(itemId, out var h) ? h : (Guid?)null);

        public Task<Guid?> GetImportBatchHouseholdIdAsync(Guid batchId, CancellationToken ct)
            => Task.FromResult(Batches.TryGetValue(batchId, out var h) ? h : (Guid?)null);

        public Task<IReadOnlyList<Guid>> GetWorkHouseholdIdsAsync(Guid workId, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<Guid>>(Works.TryGetValue(workId, out var h) ? h : []);

        public Task<IReadOnlyList<Guid>> GetEditionHouseholdIdsAsync(Guid editionId, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<Guid>>(Editions.TryGetValue(editionId, out var h) ? h : []);
    }

    /// <summary>Signs a request in as the Auth0 subject given in the X-Test-Sub header.</summary>
    private sealed class TestAuthHandler(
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
