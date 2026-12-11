using System.Diagnostics;
using CollectionsUltimate.Application.Abstractions;
using CollectionsUltimate.Domain;
using CollectionsUltimate.Infrastructure.Sql;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;
using Xunit.Abstractions;

namespace CollectionsUltimate.Api.Tests;

/// <summary>
/// Speed check for the library list: a household with 10,000 books (plus another household's
/// books in the same database), loaded the way the library page loads them, 100 at a time.
/// Each kind of request must come back within <see cref="BudgetMs"/> on CI's small test server,
/// so a change that makes big libraries slow fails the pull request. Runs only when
/// CU_TEST_SQL is set (CI starts a SQL Server).
/// </summary>
public class LibraryListSpeedSqlTests(SqlDatabaseFixture fixture, ITestOutputHelper output)
    : IClassFixture<SqlDatabaseFixture>
{
    private const int Books = 10_000;
    private const int OtherHouseholdBooks = 5_000;
    private const int PageSize = 100;   // what the library page asks for
    private const int BudgetMs = 1_000;

    [SqlFact]
    public async Task A_10000_book_library_loads_each_page_quickly()
    {
        var household = Guid.NewGuid();
        var library = Guid.NewGuid();
        await SeedAsync(household, library, Books);
        await SeedAsync(Guid.NewGuid(), Guid.NewGuid(), OtherHouseholdBooks);

        var repo = new ItemSearchRepository(new SqlConnectionFactory(fixture.ConnectionString));
        var home = new HouseholdId(household);
        // Every 10th book is Previously Owned, so 9,000 are still owned.
        const int owned = Books - Books / 10;

        Task<SearchPagedResult> Page(string? q = null, string? tag = null, bool? enriched = null,
            int skip = 0, ItemOwnership ownership = ItemOwnership.Active) =>
            repo.SearchAsync(home, null, q, tag, null, null, null, null, false, null, enriched,
                PageSize, skip, CancellationToken.None, ownership);

        var first = await Timed("First page", () => Page());
        Assert.Equal(owned, first.TotalCount);
        Assert.Equal(PageSize, first.Items.Count);
        Assert.All(first.Items, i => Assert.NotEqual("Previously Owned", i.Status));

        var deep = await Timed("Page 90 (books 8,901 to 9,000)", () => Page(skip: owned - PageSize));
        Assert.Equal(PageSize, deep.Items.Count);

        var search = await Timed("Search for two words", () => Page(q: "title 12"));
        Assert.True(search.TotalCount > 0);

        var tagged = await Timed("Tag filter", () => Page(tag: "tag 7"));
        Assert.True(tagged.TotalCount > 0);

        var enrichedOnly = await Timed("Enriched filter", () => Page(enriched: true));
        Assert.True(enrichedOnly.TotalCount > 0);

        var previous = await Timed("Previously owned", () => Page(ownership: ItemOwnership.PreviouslyOwned));
        Assert.Equal(Books / 10, previous.TotalCount);
        Assert.All(previous.Items, i => Assert.Equal("Previously Owned", i.Status));
    }

    [SqlFact]
    public async Task Ownership_splits_still_owned_from_previously_owned_books()
    {
        var household = Guid.NewGuid();
        var library = Guid.NewGuid();
        var statuses = new string?[] { null, "Owned", "On Loan", "Previously Owned", "Deleted" };
        var ids = new Dictionary<string, Guid>();

        await using (var conn = new SqlConnection(fixture.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync("""
                insert dbo.Household (Id, Name) values (@household, 'Ownership home');
                insert dbo.Library (Id, HouseholdId, Name, IsDefault) values (@library, @household, 'Main', 1);
                """, new { household, library });
            foreach (var status in statuses)
            {
                var work = Guid.NewGuid();
                var item = Guid.NewGuid();
                ids[status ?? "(none)"] = item;
                await conn.ExecuteAsync("""
                    insert dbo.Work (Id, Title) values (@work, 'A book');
                    insert dbo.LibraryItem (Id, HouseholdId, LibraryId, WorkId, Title, Status)
                        values (@item, @household, @library, @work, 'A book', @status);
                    """, new { work, item, household, library, status });
            }
        }

        var repo = new ItemSearchRepository(new SqlConnectionFactory(fixture.ConnectionString));
        async Task<Guid[]> Ids(ItemOwnership ownership) =>
            (await repo.SearchAsync(new HouseholdId(household), null, null, null, null, null, null, null, false,
                null, null, 100, 0, CancellationToken.None, ownership))
            .Items.Select(i => i.ItemId).OrderBy(x => x).ToArray();

        Assert.Equal(new[] { ids["(none)"], ids["Owned"], ids["On Loan"] }.OrderBy(x => x), await Ids(ItemOwnership.Active));
        Assert.Equal(new[] { ids["Previously Owned"] }, await Ids(ItemOwnership.PreviouslyOwned));
        Assert.Equal(ids.Values.OrderBy(x => x), await Ids(ItemOwnership.Any));
    }

    /// <summary>Runs the request once to warm up, then three times, and checks the middle time.</summary>
    private async Task<T> Timed<T>(string name, Func<Task<T>> request)
    {
        var result = await request();
        var times = new List<long>();
        for (var i = 0; i < 3; i++)
        {
            var clock = Stopwatch.StartNew();
            result = await request();
            times.Add(clock.ElapsedMilliseconds);
        }
        times.Sort();
        var median = times[1];
        output.WriteLine($"{name}: {median} ms (runs: {string.Join(", ", times)})");
        Assert.True(median <= BudgetMs, $"{name} took {median} ms; the limit is {BudgetMs} ms.");
        return result;
    }

    /// <summary>
    /// Adds a household with <paramref name="count"/> books, each with an author, an edition with
    /// an ISBN, two tags and a subject: the joins the library list makes for every book.
    /// </summary>
    private async Task SeedAsync(Guid household, Guid library, int count)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        await using var conn = new SqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync("""
            insert dbo.Household (Id, Name) values (@household, 'Big library');
            insert dbo.Library (Id, HouseholdId, Name, IsDefault) values (@library, @household, 'Main', 1);

            create table #s (k int primary key, WorkId uniqueidentifier, EditionId uniqueidentifier,
                             ItemId uniqueidentifier, PersonId uniqueidentifier);
            insert #s (k, WorkId, EditionId, ItemId, PersonId)
            select top (@count) row_number() over (order by (select null)) - 1, newid(), newid(), newid(), newid()
            from sys.all_objects a cross join sys.all_objects b;

            insert dbo.Work (Id, Title, Description, Language)
            select WorkId, concat(N'Book title ', k), concat(N'A book about history and travel, number ', k), N'en' from #s;

            insert dbo.Edition (Id, WorkId, Publisher, PublishedYear, PageCount, Format, CoverImageUrl)
            select EditionId, WorkId, concat(N'Publisher ', k % 200), 1950 + k % 75, 100 + k % 500, N'Hardcover',
                   concat(N'https://covers.example/', k, N'.jpg')
            from #s;

            insert dbo.Person (Id, DisplayName) select PersonId, concat(N'Author ', k % 3000, N' ', @suffix) from #s;
            insert dbo.WorkContributor (WorkId, PersonId, RoleId, Ordinal) select WorkId, PersonId, 1, 0 from #s;

            insert dbo.EditionIdentifier (EditionId, IdentifierTypeId, Value, NormalizedValue, IsPrimary)
            select EditionId, 2, v, v, 1
            from (select EditionId, concat('978', right(concat('0000000000', k), 10)) as v from #s) x;

            insert dbo.LibraryItem (Id, HouseholdId, LibraryId, WorkId, EditionId, Title, Status, AcquiredOn, MetadataJson)
            select ItemId, @household, @library, WorkId, EditionId, concat(N'Book title ', k),
                   case when k % 10 = 0 then N'Previously Owned' else N'Owned' end,
                   dateadd(day, -(k % 3650), cast('2026-01-01' as date)),
                   case when k % 2 = 0 then N'{"enrichedAt":"2026-01-01T00:00:00Z"}' end
            from #s;

            -- 50 tags in the household; each book gets two of them.
            create table #t (r int primary key, Id uniqueidentifier);
            insert #t (r, Id)
            select top (50) row_number() over (order by (select null)) - 1, newid() from sys.all_objects;
            insert dbo.Tag (Id, HouseholdId, Name, NormalizedName)
            select Id, @household, concat(N'tag ', r), concat(N'TAG ', r) from #t;
            insert dbo.WorkTag (WorkId, TagId)
            select s.WorkId, t.Id from #s s join #t t on t.r = s.k % 50
            union
            select s.WorkId, t.Id from #s s join #t t on t.r = (s.k + 7) % 50;

            -- 100 subject headings; each book gets one.
            create table #h (r int primary key, Id uniqueidentifier);
            insert #h (r, Id)
            select top (100) row_number() over (order by (select null)) - 1, newid() from sys.all_objects;
            insert dbo.SubjectHeading (Id, SchemeId, Text, NormalizedText)
            select Id, 1, concat(N'Subject ', r, N' ', @suffix), concat(N'SUBJECT ', r, N' ', upper(@suffix)) from #h;
            insert dbo.WorkSubject (WorkId, SubjectHeadingId)
            select s.WorkId, h.Id from #s s join #h h on h.r = s.k % 100;

            drop table #s; drop table #t; drop table #h;
            """, new { household, library, count, suffix }, commandTimeout: 300);
    }
}
