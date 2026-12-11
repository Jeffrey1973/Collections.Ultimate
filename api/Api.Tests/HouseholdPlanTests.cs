using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using CollectionsUltimate.Api.Plans;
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

public class PlanRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_free_or_missing_plan_has_the_free_limit()
    {
        Assert.Equal(100, PlanRules.BookLimit(new HouseholdPlanRecord("Free", null, null), Now, 100));
        Assert.Equal(100, PlanRules.BookLimit(null, Now, 100));
        Assert.Equal("Free", PlanRules.Effective(new HouseholdPlanRecord("Free", null, null), Now));
    }

    [Fact]
    public void A_family_plan_has_no_limit_until_it_ends()
    {
        Assert.Null(PlanRules.BookLimit(new HouseholdPlanRecord("Family", "Complimentary", null), Now, 100));
        Assert.Null(PlanRules.BookLimit(new HouseholdPlanRecord("family", "AppStore", Now.AddDays(1)), Now, 100));
        Assert.Equal(100, PlanRules.BookLimit(new HouseholdPlanRecord("Family", "AppStore", Now.AddSeconds(-1)), Now, 100));
        Assert.Equal("Free", PlanRules.Effective(new HouseholdPlanRecord("Family", "AppStore", Now.AddDays(-3)), Now));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("Owned", true)]
    [InlineData("On Loan", true)]
    [InlineData("Previously Owned", false)]
    [InlineData("previously owned", false)]
    [InlineData("Deleted", false)]
    public void Previously_owned_and_deleted_books_do_not_count(string? status, bool counts) =>
        Assert.Equal(counts, PlanRules.CountsTowardLimit(status));
}

public class BookLimitGuardTests
{
    private static readonly Guid Household = Guid.NewGuid();
    private readonly FakePlanStore _store = new();
    private readonly FixedClock _clock = new(new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero));

    private BookLimitGuard Guard(int limit = 3) =>
        new(_store, Options.Create(new PlanOptions { FreeBookLimit = limit }), _clock);

    [Fact]
    public async Task A_free_household_has_room_until_the_limit()
    {
        _store.Plan = new HouseholdPlanRecord("Free", null, null);
        _store.Books = 2;
        Assert.Null(await Guard().CheckRoomAsync(Household, CancellationToken.None));

        _store.Books = 3;
        var full = await Guard().CheckRoomAsync(Household, CancellationToken.None);
        var status = Assert.IsAssignableFrom<IStatusCodeHttpResult>(full);
        Assert.Equal(StatusCodes.Status402PaymentRequired, status.StatusCode);
    }

    [Fact]
    public async Task A_family_household_always_has_room()
    {
        _store.Plan = new HouseholdPlanRecord("Family", "Complimentary", null);
        _store.Books = 10_000;
        Assert.Null(await Guard().CheckRoomAsync(Household, CancellationToken.None));
    }

    [Fact]
    public async Task A_lapsed_family_plan_is_held_to_the_free_limit()
    {
        _store.Plan = new HouseholdPlanRecord("Family", "AppStore", _clock.GetUtcNow().AddDays(-1));
        _store.Books = 3;
        Assert.NotNull(await Guard().CheckRoomAsync(Household, CancellationToken.None));
    }

    [Fact]
    public async Task The_summary_shows_the_plan_and_the_books_counted()
    {
        _store.Plan = new HouseholdPlanRecord("Free", null, null);
        _store.Books = 2;
        var summary = await Guard(limit: 100).SummarizeAsync(Household, CancellationToken.None);
        Assert.Equal(new HouseholdPlanSummary("Free", null, null, 100, 2), summary);

        _store.Plan = null;
        Assert.Null(await Guard().SummarizeAsync(Household, CancellationToken.None));
    }
}

/// <summary>Runs the real plan endpoint with the database replaced by a fake.</summary>
public class HouseholdPlanEndpointTests : IAsyncLifetime
{
    private static readonly Guid Household = Guid.NewGuid();
    private readonly FakePlanStore _store = new() { Plan = new HouseholdPlanRecord("Free", null, null), Books = 42 };
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication(TestAuth.Scheme)
            .AddScheme<AuthenticationSchemeOptions, TestAuth>(TestAuth.Scheme, _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddHouseholdPlans(builder.Configuration);
        builder.Services.AddSingleton<IHouseholdPlanStore>(_store);

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapHouseholdPlans();
        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private Task<HttpResponseMessage> Get(bool signedIn = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/households/{Household}/plan");
        if (signedIn) request.Headers.Add(TestAuth.Header, "auth0|alice");
        return _client.SendAsync(request);
    }

    [Fact]
    public async Task Members_see_the_plan_limit_and_book_count()
    {
        var response = await Get();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Free", json.RootElement.GetProperty("plan").GetString());
        Assert.Equal(100, json.RootElement.GetProperty("bookLimit").GetInt32());
        Assert.Equal(42, json.RootElement.GetProperty("books").GetInt32());
    }

    [Fact]
    public async Task Family_households_have_no_limit()
    {
        _store.Plan = new HouseholdPlanRecord("Family", "Complimentary", null);
        using var json = JsonDocument.Parse(await (await Get()).Content.ReadAsStringAsync());
        Assert.Equal("Family", json.RootElement.GetProperty("plan").GetString());
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("bookLimit").ValueKind);
    }

    [Fact]
    public async Task Signed_out_requests_are_refused() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get(signedIn: false)).StatusCode);

    [Fact]
    public async Task An_unknown_household_is_not_found()
    {
        _store.Plan = null;
        Assert.Equal(HttpStatusCode.NotFound, (await Get()).StatusCode);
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

internal sealed class FakePlanStore : IHouseholdPlanStore
{
    public HouseholdPlanRecord? Plan { get; set; }
    public int Books { get; set; }

    public Task<HouseholdPlanRecord?> GetAsync(Guid householdId, CancellationToken ct) => Task.FromResult(Plan);
    public Task<int> CountBooksAsync(Guid householdId, CancellationToken ct) => Task.FromResult(Books);
}

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
