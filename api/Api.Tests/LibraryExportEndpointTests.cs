using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using CollectionsUltimate.Api.Export;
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

/// <summary>Runs the real export endpoint with the database replaced by fakes.</summary>
public class LibraryExportEndpointTests : IAsyncLifetime
{
    private static readonly Guid Household = Guid.NewGuid();
    private static readonly Guid MainLibrary = Guid.NewGuid();

    private readonly FakeItems _items = new();
    private readonly FakeLibraries _libraries = new();
    private WebApplication _app = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _libraries.Items.Add(new Library { Id = new LibraryId(MainLibrary), HouseholdId = new HouseholdId(Household), Name = "Main" });

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication(TestAuth.Scheme)
            .AddScheme<AuthenticationSchemeOptions, TestAuth>(TestAuth.Scheme, _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IItemSearchRepository>(_items);
        builder.Services.AddSingleton<ILibraryRepository>(_libraries);

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        _app.MapLibraryExport();
        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private Task<HttpResponseMessage> Get(string query = "", bool signedIn = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/households/{Household}/export.csv{query}");
        if (signedIn) request.Headers.Add(TestAuth.Header, "auth0|alice");
        return _client.SendAsync(request);
    }

    [Fact]
    public async Task Signed_out_request_gets_401()
    {
        var response = await Get(signedIn: false);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_items.Calls);
    }

    [Fact]
    public async Task Returns_every_book_across_pages_as_a_csv_download()
    {
        _items.Total = LibraryExportEndpoints.PageSize + 3;

        var response = await Get();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("collections-ultimate-", response.Content.Headers.ContentDisposition?.FileNameStar
                                                   ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes.Take(3).ToArray());
        var lines = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(_items.Total + 1, lines.Length); // header + every book
        Assert.Equal(new[] { 0, LibraryExportEndpoints.PageSize }, _items.Calls.Select(c => c.Skip).ToArray());
        Assert.All(_items.Calls, c => Assert.Null(c.Library));
    }

    [Fact]
    public async Task Library_filter_must_belong_to_the_household()
    {
        var response = await Get($"?libraryId={Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(_items.Calls);

        response = await Get("?libraryId=not-a-guid");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Library_filter_is_passed_to_the_search()
    {
        _items.Total = 1;
        var response = await Get($"?libraryId={MainLibrary}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(MainLibrary, Assert.Single(_items.Calls).Library);
        Assert.Contains(",Main,", await response.Content.ReadAsStringAsync());
    }

    private sealed class FakeItems : IItemSearchRepository
    {
        public int Total { get; set; }
        public List<(Guid? Library, int Skip)> Calls { get; } = [];

        public Task<SearchPagedResult> SearchAsync(HouseholdId householdId, LibraryId? libraryId, string? query,
            string? tag, string? subject, string? barcode, string? status, Guid? locationId, bool noLocation,
            bool? verified, bool? enriched, int take, int skip, CancellationToken ct,
            ItemOwnership ownership = ItemOwnership.Any, ItemSort sort = ItemSort.Recent)
        {
            Calls.Add((libraryId?.Value, skip));
            var count = Math.Max(0, Math.Min(take, Total - skip));
            var items = Enumerable.Range(0, count)
                .Select(n => LibraryCsvTests.Book(title: $"Book {skip + n}", libraryId: libraryId?.Value ?? MainLibrary))
                .ToList();
            return Task.FromResult(new SearchPagedResult(Total, items));
        }

        public Task<IReadOnlyList<ItemSearchResult>> GetByIdsAsync(HouseholdId householdId, IReadOnlyList<Guid> itemIds, CancellationToken ct)
            => throw new NotSupportedException();
        public Task<IReadOnlyList<DuplicateGroup>> FindDuplicatesAsync(HouseholdId householdId, CancellationToken ct)
            => throw new NotSupportedException();
    }

    private sealed class FakeLibraries : ILibraryRepository
    {
        public List<Library> Items { get; } = [];

        public Task<IReadOnlyList<Library>> ListByHouseholdAsync(HouseholdId householdId, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<Library>>(Items.Where(l => l.HouseholdId == householdId).ToList());

        public Task<Library?> GetByIdAsync(LibraryId id, CancellationToken ct) => throw new NotSupportedException();
        public Task<Library?> GetDefaultAsync(HouseholdId householdId, CancellationToken ct) => throw new NotSupportedException();
        public Task CreateAsync(Library library, CancellationToken ct) => throw new NotSupportedException();
        public Task UpdateAsync(LibraryId id, string name, string? description, CancellationToken ct) => throw new NotSupportedException();
        public Task DeleteAsync(LibraryId id, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<LibraryMemberDetail>> ListMembersAsync(LibraryId libraryId, CancellationToken ct) => throw new NotSupportedException();
        public Task AddMemberAsync(LibraryId libraryId, AccountId accountId, string role, CancellationToken ct) => throw new NotSupportedException();
        public Task UpdateMemberRoleAsync(LibraryId libraryId, AccountId accountId, string role, CancellationToken ct) => throw new NotSupportedException();
        public Task RemoveMemberAsync(LibraryId libraryId, AccountId accountId, CancellationToken ct) => throw new NotSupportedException();
        public Task<LibraryMember?> GetMemberAsync(LibraryId libraryId, AccountId accountId, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<Library>> ListByAccountAsync(HouseholdId householdId, AccountId accountId, CancellationToken ct) => throw new NotSupportedException();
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
