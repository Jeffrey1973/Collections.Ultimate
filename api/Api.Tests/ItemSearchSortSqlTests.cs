using CollectionsUltimate.Application.Abstractions;
using CollectionsUltimate.Domain;
using CollectionsUltimate.Infrastructure.Sql;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

/// <summary>
/// The library list can be sorted by newest, title, author or shelf. The list loads a page at a
/// time, so the server must sort the whole library and page through it in that order.
/// The SQL part runs on a real SQL Server only when CU_TEST_SQL is set.
/// </summary>
public class ItemSearchSortSqlTests(SqlDatabaseFixture fixture) : IClassFixture<SqlDatabaseFixture>
{
    [Theory]
    [InlineData("title", ItemSort.Title)]
    [InlineData(" Author ", ItemSort.Author)]
    [InlineData("shelf", ItemSort.Shelf)]
    [InlineData("location", ItemSort.Shelf)]
    [InlineData("recent", ItemSort.Recent)]
    [InlineData(null, ItemSort.Recent)]
    [InlineData("nonsense", ItemSort.Recent)]
    public void Sort_values_are_read_with_newest_first_as_the_default(string? value, ItemSort expected)
        => Assert.Equal(expected, ItemSortParser.Parse(value));

    [SqlFact]
    public async Task Each_sort_orders_the_whole_library_and_pages_through_it_in_that_order()
    {
        var household = Guid.NewGuid();
        var library = Guid.NewGuid();
        var shelfA = Guid.NewGuid();
        var shelfB = Guid.NewGuid();
        Guid zebra = Guid.NewGuid(), apple = Guid.NewGuid(), middle = Guid.NewGuid(), banana = Guid.NewGuid();
        Guid adams = Guid.NewGuid(), brown = Guid.NewGuid(), cole = Guid.NewGuid();
        Guid wZebra = Guid.NewGuid(), wApple = Guid.NewGuid(), wMiddle = Guid.NewGuid(), wBanana = Guid.NewGuid();

        await using (var conn = new SqlConnection(fixture.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync("""
                insert dbo.Household (Id, Name) values (@household, 'Sort home');
                insert dbo.Library (Id, HouseholdId, Name, IsDefault) values (@library, @household, 'Main', 1);
                -- Shelf order puts "Zulu shelf" first, so shelves sort by their order, not their name.
                insert dbo.HouseholdLocation (Id, HouseholdId, Name, SortOrder) values
                    (@shelfA, @household, N'Zulu shelf', 1),
                    (@shelfB, @household, N'Alpha shelf', 2);

                insert dbo.Work (Id, Title) values
                    (@wZebra, N'The Zebra Book'), (@wApple, N'Apple Tales'),
                    (@wMiddle, N'A Middle Story'), (@wBanana, N'Banana');

                insert dbo.Person (Id, DisplayName, SortName) values
                    (@adams, N'Adams Ann', null),
                    (@brown, N'Brown Bea', N''),
                    (@cole, N'Zed Cole', N'Cole, Zed');
                insert dbo.WorkContributor (WorkId, PersonId, RoleId, Ordinal) values
                    (@wZebra, @adams, 1, 0), (@wApple, @brown, 1, 0), (@wBanana, @cole, 1, 0);

                insert dbo.LibraryItem (Id, HouseholdId, LibraryId, WorkId, Title, LocationId, AcquiredOn, Status) values
                    (@zebra,  @household, @library, @wZebra,  N'The Zebra Book', @shelfB, '2024-01-01', N'Owned'),
                    (@apple,  @household, @library, @wApple,  N'Apple Tales',    @shelfA, '2025-01-01', N'Owned'),
                    (@middle, @household, @library, @wMiddle, N'A Middle Story', null,    '2023-01-01', N'Owned'),
                    (@banana, @household, @library, @wBanana, N'Banana',         @shelfA, '2022-01-01', N'Owned');
                """, new { household, library, shelfA, shelfB, zebra, apple, middle, banana, adams, brown, cole, wZebra, wApple, wMiddle, wBanana });
        }

        var repo = new ItemSearchRepository(new SqlConnectionFactory(fixture.ConnectionString));
        async Task<Guid[]> Order(ItemSort sort, int take = 100, int skip = 0)
        {
            var page = await repo.SearchAsync(new HouseholdId(household), null, null, null, null, null, null, null,
                false, null, null, take, skip, CancellationToken.None, ItemOwnership.Any, sort);
            Assert.Equal(4, page.TotalCount);
            return page.Items.Select(b => b.ItemId).ToArray();
        }

        Assert.Equal(new[] { apple, zebra, middle, banana }, await Order(ItemSort.Recent));
        // "The" and "A" are skipped: Apple, Banana, Middle, Zebra.
        Assert.Equal(new[] { apple, banana, middle, zebra }, await Order(ItemSort.Title));
        // Sort name when there is one ("Cole, Zed"), else the display name; no author comes last.
        Assert.Equal(new[] { zebra, apple, banana, middle }, await Order(ItemSort.Author));
        // Shelf order first, title within a shelf, books on no shelf last.
        Assert.Equal(new[] { apple, banana, zebra, middle }, await Order(ItemSort.Shelf));

        // The second page carries on in the same order.
        Assert.Equal(new[] { middle, zebra }, await Order(ItemSort.Title, take: 2, skip: 2));
        Assert.Equal(new[] { banana, middle }, await Order(ItemSort.Author, take: 2, skip: 2));
    }
}
