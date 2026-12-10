using CollectionsUltimate.Domain;
using CollectionsUltimate.Infrastructure.Sql;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

/// <summary>
/// The CSV export pages through the item search, so books whose sort keys tie must not repeat or go
/// missing at a page boundary. Runs on a real SQL Server only when CU_TEST_SQL is set.
/// </summary>
public class ItemSearchPagingSqlTests(SqlDatabaseFixture fixture) : IClassFixture<SqlDatabaseFixture>
{
    [SqlFact]
    public async Task Paging_through_books_with_tied_dates_and_titles_returns_each_row_once()
    {
        var household = Guid.NewGuid();
        var library = Guid.NewGuid();
        var seriesA = Guid.NewGuid();
        var seriesB = Guid.NewGuid();
        var items = Enumerable.Range(0, 7).Select(_ => (Work: Guid.NewGuid(), Item: Guid.NewGuid())).ToList();
        var suffix = Guid.NewGuid().ToString("N")[..8];

        await using (var conn = new SqlConnection(fixture.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync("""
                insert dbo.Household (Id, Name) values (@household, 'Paging home');
                insert dbo.Library (Id, HouseholdId, Name, IsDefault) values (@library, @household, 'Main', 1);
                """, new { household, library });
            foreach (var (work, item) in items)
            {
                await conn.ExecuteAsync("""
                    insert dbo.Work (Id, Title) values (@work, 'Same title');
                    insert dbo.LibraryItem (Id, HouseholdId, LibraryId, WorkId, Title, AcquiredOn)
                        values (@item, @household, @library, @work, 'Same title', '2025-06-01');
                    """, new { work, item, household, library });
            }
            // The first book is in two series, so the search returns it on two rows.
            await conn.ExecuteAsync("""
                insert dbo.Series (Id, Name, NormalizedName) values
                    (@seriesA, 'Series A', @normA), (@seriesB, 'Series B', @normB);
                insert dbo.WorkSeries (WorkId, SeriesId, VolumeNumber) values
                    (@work, @seriesA, '1'), (@work, @seriesB, '2');
                """, new { seriesA, seriesB, normA = "SERIES A " + suffix, normB = "SERIES B " + suffix, work = items[0].Work });
        }

        var repo = new ItemSearchRepository(new SqlConnectionFactory(fixture.ConnectionString));
        var seen = new List<(Guid Item, string? Series)>();
        for (var skip = 0; ; skip += 2)
        {
            var page = await repo.SearchAsync(new HouseholdId(household), null, null, null, null, null, null,
                null, false, null, null, take: 2, skip: skip, CancellationToken.None);
            seen.AddRange(page.Items.Select(r => (r.ItemId, r.SeriesName)));
            if (page.Items.Count < 2) break;
        }

        Assert.Equal(items.Count + 1, seen.Count);       // 7 books, one of them on two rows
        Assert.Equal(seen.Count, seen.Distinct().Count()); // no row twice
        Assert.Equal(items.Select(x => x.Item).OrderBy(x => x), seen.Select(s => s.Item).Distinct().OrderBy(x => x));
    }
}
