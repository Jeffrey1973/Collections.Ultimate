using CollectionsUltimate.Domain;
using CollectionsUltimate.Infrastructure.Sql;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

/// <summary>
/// Deletes that a route authorizes through one household or item must not reach another's rows.
/// Runs on a real SQL Server only when CU_TEST_SQL is set.
/// </summary>
public class ScopedDeleteSqlTests(SqlDatabaseFixture fixture) : IClassFixture<SqlDatabaseFixture>
{
    private sealed record Seed(Guid Mine, Guid Theirs, Guid MyWork, Guid TheirWork, Guid MyItem, Guid TheirItem, Guid TheirEvent);

    private static async Task<Seed> SeedAsync(SqlConnection conn)
    {
        var s = new Seed(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await conn.ExecuteAsync("""
            insert dbo.Household (Id, Name) values (@Mine, 'Mine'), (@Theirs, 'Theirs');
            insert dbo.Work (Id, Title) values (@MyWork, 'My book'), (@TheirWork, 'Their book');
            insert dbo.LibraryItem (Id, HouseholdId, WorkId, Title) values
                (@MyItem, @Mine, @MyWork, 'My book'),
                (@TheirItem, @Theirs, @TheirWork, 'Their book');
            insert dbo.ItemEvent (Id, ItemId, EventTypeId) values (@TheirEvent, @TheirItem, 5);
            """, s);
        return s;
    }

    private static Task<int> Count(SqlConnection conn, string sql, object p) => conn.ExecuteScalarAsync<int>(sql, p);

    [SqlFact]
    public async Task Event_is_only_deleted_through_its_own_item()
    {
        await using var conn = new SqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        var s = await SeedAsync(conn);
        var repo = new ItemEventRepository(new SqlConnectionFactory(fixture.ConnectionString));

        Assert.False(await repo.DeleteAsync(new ItemId(s.MyItem), s.TheirEvent, default));
        Assert.False(await repo.DeleteAsync(new ItemId(Guid.NewGuid()), s.TheirEvent, default));
        Assert.Equal(1, await Count(conn, "select count(*) from dbo.ItemEvent where Id = @TheirEvent", s));

        Assert.True(await repo.DeleteAsync(new ItemId(s.TheirItem), s.TheirEvent, default));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.ItemEvent where Id = @TheirEvent", s));
    }

    [SqlFact]
    public async Task Household_delete_leaves_other_households_books_alone()
    {
        await using var conn = new SqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        var s = await SeedAsync(conn);
        await conn.ExecuteAsync("delete dbo.ItemEvent where Id = @TheirEvent", s);
        var repo = new LibraryItemRepository(new SqlConnectionFactory(fixture.ConnectionString));

        Assert.False(await repo.DeleteFromHouseholdAsync(new ItemId(s.TheirItem), new HouseholdId(s.Mine), default));
        Assert.Equal(1, await Count(conn, "select count(*) from dbo.LibraryItem where Id = @TheirItem", s));

        Assert.True(await repo.DeleteFromHouseholdAsync(new ItemId(s.MyItem), new HouseholdId(s.Mine), default));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.LibraryItem where Id = @MyItem", s));
    }
}
