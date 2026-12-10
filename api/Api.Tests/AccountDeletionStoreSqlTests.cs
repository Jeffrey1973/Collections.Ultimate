using System.Text.RegularExpressions;
using CollectionsUltimate.Api.Accounts;
using CollectionsUltimate.Infrastructure.Sql;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

/// <summary>
/// Runs on a real SQL Server only when CU_TEST_SQL is set to a server connection string
/// (CI starts one). Builds a fresh database from Db/schema/full_schema.sql plus the
/// migrations, so a table the delete forgets makes the transaction fail here.
/// </summary>
public sealed class SqlFactAttribute : FactAttribute
{
    public const string EnvVar = "CU_TEST_SQL";

    public SqlFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(EnvVar)))
            Skip = $"Set {EnvVar} to a SQL Server connection string to run database tests.";
    }
}

public sealed class SqlDatabaseFixture : IAsyncLifetime
{
    private string? _server;
    private string _name = "";
    public string ConnectionString { get; private set; } = "";

    public async Task InitializeAsync()
    {
        _server = Environment.GetEnvironmentVariable(SqlFactAttribute.EnvVar);
        if (string.IsNullOrWhiteSpace(_server)) return;

        _name = "cu_test_" + Guid.NewGuid().ToString("N")[..12];
        // A freshly started server can refuse logins for a little while.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var master = new SqlConnection(_server);
                await master.OpenAsync();
                await master.ExecuteAsync($"create database [{_name}];");
                break;
            }
            catch (SqlException) when (attempt < 30)
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
            }
        }

        ConnectionString = new SqlConnectionStringBuilder(_server) { InitialCatalog = _name }.ConnectionString;

        var db = FindDbFolder();
        var scripts = new List<string> { Path.Combine(db, "schema", "full_schema.sql") };
        scripts.AddRange(Directory.GetFiles(Path.Combine(db, "migrations"), "*.sql")
            .Where(f => int.TryParse(Path.GetFileName(f)[..4], out var n) && n >= 20)
            .OrderBy(f => f, StringComparer.Ordinal));

        await using var conn = new SqlConnection(ConnectionString);
        await conn.OpenAsync();
        foreach (var script in scripts)
        {
            var text = await File.ReadAllTextAsync(script);
            foreach (var batch in Regex.Split(text, @"^\s*GO\s*;?\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(batch)) continue;
                try { await conn.ExecuteAsync(batch, commandTimeout: 120); }
                catch (SqlException ex) { throw new InvalidOperationException($"{Path.GetFileName(script)} failed: {ex.Message}", ex); }
            }
        }
    }

    public async Task DisposeAsync()
    {
        if (string.IsNullOrWhiteSpace(_server) || _name.Length == 0) return;
        SqlConnection.ClearAllPools();
        await using var master = new SqlConnection(_server);
        await master.OpenAsync();
        await master.ExecuteAsync($"alter database [{_name}] set single_user with rollback immediate; drop database [{_name}];");
    }

    private static string FindDbFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "api", "Db");
            if (Directory.Exists(Path.Combine(candidate, "migrations"))) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not find api/Db above the test output folder.");
    }
}

public class AccountDeletionStoreSqlTests(SqlDatabaseFixture fixture) : IClassFixture<SqlDatabaseFixture>
{
    private sealed record Ids
    {
        public Guid Alice { get; } = Guid.NewGuid();
        public Guid Bob { get; } = Guid.NewGuid();
        public Guid Solo { get; } = Guid.NewGuid();          // Alice only
        public Guid Shared { get; } = Guid.NewGuid();        // Alice (Owner) + Bob (Member)
        public Guid BobHome { get; } = Guid.NewGuid();       // Bob only
        public Guid SoloLib { get; } = Guid.NewGuid();
        public Guid SharedLib { get; } = Guid.NewGuid();
        public Guid BobLib { get; } = Guid.NewGuid();
        public Guid SoloWork { get; } = Guid.NewGuid();
        public Guid SoloEdition { get; } = Guid.NewGuid();
        public Guid SoloItem { get; } = Guid.NewGuid();
        public Guid SharedWork { get; } = Guid.NewGuid();
        public Guid SharedEdition { get; } = Guid.NewGuid();
        public Guid SharedItem { get; } = Guid.NewGuid();
        public Guid BobWork { get; } = Guid.NewGuid();
        public Guid BobItem { get; } = Guid.NewGuid();
        public Guid Tag { get; } = Guid.NewGuid();
        public Guid Batch { get; } = Guid.NewGuid();
        public Guid Person { get; } = Guid.NewGuid();
        public Guid Location { get; } = Guid.NewGuid();
        public Guid AliceOnlyLib { get; } = Guid.NewGuid();      // in Shared, only Alice is a member
        public Guid SoloCopyOfShared { get; } = Guid.NewGuid();  // Alice's own copy of the shared work
        public Guid SoloEditionOfShared { get; } = Guid.NewGuid();
    }

    private async Task<Ids> SeedAsync(SqlConnection conn)
    {
        var x = new Ids();
        var p = new
        {
            x.Alice, x.Bob, x.Solo, x.Shared, x.BobHome, x.SoloLib, x.SharedLib, x.BobLib,
            x.SoloWork, x.SoloEdition, x.SoloItem, x.SharedWork, x.SharedEdition, x.SharedItem,
            x.BobWork, x.BobItem, x.Tag, x.Batch, x.Person, x.Location,
            x.AliceOnlyLib, x.SoloCopyOfShared, x.SoloEditionOfShared,
            SoloEditionOfSharedCover = $"/uploads/covers/{x.SoloEditionOfShared}/front.jpg",
            AliceSub = "auth0|alice-" + x.Alice.ToString("N"),
            BobSub = "auth0|bob-" + x.Bob.ToString("N"),
            SoloCover = $"/uploads/covers/{x.SoloEdition}/front.jpg",
            SoloItemCover = $"/uploads/item-covers/{x.SoloItem}/photo.jpg",
            SoloImage = "https://covers.openlibrary.org/b/id/1-L.jpg",
        };

        await conn.ExecuteAsync("""
            insert dbo.Account (Id, DisplayName, Email, Auth0Sub) values
                (@Alice, 'Alice', 'alice@example.com', @AliceSub),
                (@Bob, 'Bob', 'bob@example.com', @BobSub);
            insert dbo.Household (Id, Name) values (@Solo, 'Alice home'), (@Shared, 'Shared home'), (@BobHome, 'Bob home');
            insert dbo.AccountHousehold (AccountId, HouseholdId, Role, CreatedUtc) values
                (@Alice, @Solo, 'Owner', '2025-01-01'),
                (@Alice, @Shared, 'Owner', '2025-01-01'),
                (@Bob, @Shared, 'Member', '2025-02-01'),
                (@Bob, @BobHome, 'Owner', '2025-01-01');
            insert dbo.Library (Id, HouseholdId, Name, IsDefault) values
                (@SoloLib, @Solo, 'Main Library', 1), (@SharedLib, @Shared, 'Main Library', 1), (@BobLib, @BobHome, 'Main Library', 1),
                (@AliceOnlyLib, @Shared, 'Alice shelf', 0);
            insert dbo.LibraryMember (LibraryId, AccountId, Role, CreatedUtc) values
                (@SoloLib, @Alice, 'Owner', '2025-01-01'),
                (@SharedLib, @Alice, 'Owner', '2025-01-01'),
                (@SharedLib, @Bob, 'Member', '2025-02-01'),
                (@BobLib, @Bob, 'Owner', '2025-01-01'),
                (@AliceOnlyLib, @Alice, 'Owner', '2025-03-01');
            insert dbo.HouseholdLocation (Id, HouseholdId, Name) values (@Location, @Solo, 'Den');
            insert dbo.HouseholdCategory (HouseholdId, Name) values (@Solo, 'Fiction');
            insert dbo.Person (Id, DisplayName) values (@Person, 'Some Author');

            insert dbo.Work (Id, Title) values (@SoloWork, 'Solo book'), (@SharedWork, 'Shared book'), (@BobWork, 'Bob book');
            insert dbo.Edition (Id, WorkId, CoverImageUrl) values
                (@SoloEdition, @SoloWork, @SoloCover), (@SharedEdition, @SharedWork, null),
                (@SoloEditionOfShared, @SharedWork, @SoloEditionOfSharedCover);
            insert dbo.EditionIdentifier (EditionId, IdentifierTypeId, Value, NormalizedValue) values (@SoloEdition, 2, '978-0-14-044913-6', '9780140449136');
            insert dbo.EditionImage (Id, EditionId, ImageSize, Url) values (newid(), @SoloEdition, 'L', @SoloImage);
            insert dbo.WorkContributor (WorkId, PersonId, RoleId) values (@SoloWork, @Person, 1);

            insert dbo.LibraryItem (Id, HouseholdId, LibraryId, WorkId, EditionId, Title, LocationId, CustomCoverUrl) values
                (@SoloItem, @Solo, @SoloLib, @SoloWork, @SoloEdition, 'Solo book', @Location, @SoloItemCover),
                (@SharedItem, @Shared, @SharedLib, @SharedWork, @SharedEdition, 'Shared book', null, null),
                (@BobItem, @BobHome, @BobLib, @BobWork, null, 'Bob book', null, null),
                (@SoloCopyOfShared, @Solo, @SoloLib, @SharedWork, @SoloEditionOfShared, 'Shared book (Alice copy)', null, null);

            insert dbo.Tag (Id, HouseholdId, Name, NormalizedName) values (@Tag, @Solo, 'Favourites', 'FAVOURITES');
            insert dbo.WorkTag (WorkId, TagId) values (@SoloWork, @Tag);
            insert dbo.ImportBatch (Id, HouseholdId, FileName) values (@Batch, @Solo, 'books.csv');
            insert dbo.ImportRow (BatchId, RowNumber) values (@Batch, 1);

            insert dbo.ItemEvent (ItemId, EventTypeId, AccountId) select @SoloItem, min(Id), @Alice from dbo.ItemEventType;
            insert dbo.ItemEvent (ItemId, EventTypeId, AccountId) select @SharedItem, min(Id), @Alice from dbo.ItemEventType;

            insert dbo.AccountInvitation (Token, Email, InvitedByAccountId, HouseholdId, ExpiresUtc) values
                (newid(), 'friend@example.com', @Alice, @Shared, dateadd(day, 7, sysdatetimeoffset()));
            insert dbo.UserPreference (AccountId, [Key], Value) values (@Alice, 'view', '{}');
            """, p);

        return x;
    }

    private static Task<int> Count(SqlConnection conn, string sql, object param) => conn.ExecuteScalarAsync<int>(sql, param);

    [SqlFact]
    public async Task Deleting_an_account_removes_its_own_household_and_leaves_shared_and_other_data()
    {
        await using var conn = new SqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        var x = await SeedAsync(conn);

        var store = new AccountDeletionStore(new SqlConnectionFactory(fixture.ConnectionString));
        Assert.Equal(x.Alice, await store.FindAccountIdAsync("auth0|alice-" + x.Alice.ToString("N"), CancellationToken.None));

        var result = await store.DeleteAccountAsync(x.Alice, CancellationToken.None);

        // What the endpoint cleans up afterwards
        Assert.Equal(1, result.HouseholdsDeleted);
        Assert.Equal(new[] { x.SoloItem, x.SoloCopyOfShared }.OrderBy(g => g), result.ItemIds.OrderBy(g => g));
        Assert.Contains($"/uploads/covers/{x.SoloEdition}/front.jpg", result.CoverUrls);
        Assert.Contains($"/uploads/covers/{x.SoloEditionOfShared}/front.jpg", result.CoverUrls);
        Assert.Contains($"/uploads/item-covers/{x.SoloItem}/photo.jpg", result.CoverUrls);

        // Alice and everything only she had are gone
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.Account where Id = @Alice", new { x.Alice }));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.Household where Id = @Solo", new { x.Solo }));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.LibraryItem where Id = @SoloItem", new { x.SoloItem }));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.Work where Id = @SoloWork", new { x.SoloWork }));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.Edition where Id = @SoloEdition", new { x.SoloEdition }));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.Library where Id = @SoloLib", new { x.SoloLib }));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.Tag where Id = @Tag", new { x.Tag }));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.ImportBatch where Id = @Batch", new { x.Batch }));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.HouseholdLocation where HouseholdId = @Solo", new { x.Solo }));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.HouseholdCategory where HouseholdId = @Solo", new { x.Solo }));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.UserPreference where AccountId = @Alice", new { x.Alice }));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.AccountInvitation where InvitedByAccountId = @Alice", new { x.Alice }));

        // The shared household keeps its books, and Bob now owns it
        Assert.Equal(1, await Count(conn, "select count(*) from dbo.Household where Id = @Shared", new { x.Shared }));
        Assert.Equal(1, await Count(conn, "select count(*) from dbo.LibraryItem where Id = @SharedItem", new { x.SharedItem }));
        Assert.Equal(1, await Count(conn, "select count(*) from dbo.Edition where Id = @SharedEdition", new { x.SharedEdition }));
        Assert.Equal(1, await Count(conn, "select count(*) from dbo.Work where Id = @SharedWork", new { x.SharedWork }));

        // Alice's own edition of a work another household also owns is still removed
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.Edition where Id = @SoloEditionOfShared", new { x.SoloEditionOfShared }));

        // A shared-household library only Alice belonged to is handed to Bob, not left with no one
        Assert.Equal("Owner", await conn.ExecuteScalarAsync<string>(
            "select Role from dbo.LibraryMember where AccountId = @Bob and LibraryId = @AliceOnlyLib", new { x.Bob, x.AliceOnlyLib }));
        Assert.Equal("Owner", await conn.ExecuteScalarAsync<string>(
            "select Role from dbo.AccountHousehold where AccountId = @Bob and HouseholdId = @Shared", new { x.Bob, x.Shared }));
        Assert.Equal("Owner", await conn.ExecuteScalarAsync<string>(
            "select Role from dbo.LibraryMember where AccountId = @Bob and LibraryId = @SharedLib", new { x.Bob, x.SharedLib }));
        Assert.Equal(1, await Count(conn,
            "select count(*) from dbo.ItemEvent where ItemId = @SharedItem and AccountId is null", new { x.SharedItem }));

        // Bob's own household is untouched
        Assert.Equal(1, await Count(conn, "select count(*) from dbo.Account where Id = @Bob", new { x.Bob }));
        Assert.Equal(1, await Count(conn, "select count(*) from dbo.LibraryItem where Id = @BobItem", new { x.BobItem }));
        Assert.Equal(1, await Count(conn, "select count(*) from dbo.Work where Id = @BobWork", new { x.BobWork }));
    }

    [SqlFact]
    public async Task An_account_that_is_only_a_member_somewhere_leaves_the_owner_in_place()
    {
        await using var conn = new SqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        var x = await SeedAsync(conn);

        var store = new AccountDeletionStore(new SqlConnectionFactory(fixture.ConnectionString));
        var result = await store.DeleteAccountAsync(x.Bob, CancellationToken.None);

        Assert.Equal(1, result.HouseholdsDeleted); // Bob home
        Assert.Equal(new[] { x.BobItem }, result.ItemIds);
        Assert.Equal("Owner", await conn.ExecuteScalarAsync<string>(
            "select Role from dbo.AccountHousehold where AccountId = @Alice and HouseholdId = @Shared", new { x.Alice, x.Shared }));
        Assert.Equal(1, await Count(conn,
            "select count(*) from dbo.AccountHousehold where HouseholdId = @Shared", new { x.Shared }));
        Assert.Equal(1, await Count(conn, "select count(*) from dbo.LibraryItem where Id = @SharedItem", new { x.SharedItem }));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.Work where Id = @BobWork", new { x.BobWork }));
    }
}
