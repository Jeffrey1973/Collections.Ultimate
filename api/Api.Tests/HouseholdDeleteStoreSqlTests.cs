using CollectionsUltimate.Api.Households;
using CollectionsUltimate.Api.Invites;
using CollectionsUltimate.Infrastructure.Sql;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

/// <summary>Deleting a household against a real SQL Server (runs when CU_TEST_SQL is set).</summary>
public class HouseholdDeleteStoreSqlTests(SqlDatabaseFixture fixture) : IClassFixture<SqlDatabaseFixture>
{
    private sealed record Seed(Guid Owner, Guid Household, Guid Library, Guid Work, Guid Item);

    private static async Task<Seed> SeedAsync(SqlConnection conn)
    {
        var s = new Seed(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await conn.ExecuteAsync("""
            insert dbo.Account (Id, DisplayName, Email, Auth0Sub) values (@Owner, 'Jeff', null, 'auth0|d-' + cast(@Owner as nvarchar(36)));
            insert dbo.Household (Id, Name) values (@Household, 'Spare');
            insert dbo.AccountHousehold (AccountId, HouseholdId, Role) values (@Owner, @Household, 'Owner');
            insert dbo.Library (Id, HouseholdId, Name, IsDefault) values (@Library, @Household, 'Main Library', 1);
            insert dbo.LibraryMember (LibraryId, AccountId, Role) values (@Library, @Owner, 'Owner');
            insert dbo.HouseholdLocation (Id, HouseholdId, Name) values (newid(), @Household, 'Den');
            insert dbo.HouseholdCategory (HouseholdId, Name) values (@Household, 'Fiction');
            insert dbo.AccountInvitation (Token, Email, InvitedByAccountId, HouseholdId, Role, ExpiresUtc, AcceptedUtc) values
                (cast(newid() as nvarchar(200)), null, @Owner, @Household, 'Member', dateadd(day, 7, sysdatetimeoffset()), null),
                (cast(newid() as nvarchar(200)), null, @Owner, @Household, 'Member', dateadd(day, -1, sysdatetimeoffset()), sysdatetimeoffset());
            """, s);
        return s;
    }

    private static Task<int> Count(SqlConnection conn, string sql, object p) => conn.ExecuteScalarAsync<int>(sql, p);

    [SqlFact]
    public async Task An_empty_household_is_deleted_with_its_libraries_shelves_and_invite_links()
    {
        await using var conn = new SqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        var s = await SeedAsync(conn);

        var outcome = await new HouseholdDeleteStore(new SqlConnectionFactory(fixture.ConnectionString))
            .DeleteIfEmptyAsync(s.Household, default);

        Assert.Equal(HouseholdDeleteOutcome.Deleted, outcome);
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.Household where Id = @Household", s));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.Library where HouseholdId = @Household", s));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.AccountInvitation where HouseholdId = @Household", s));
        Assert.Equal(0, await Count(conn, "select count(*) from dbo.AccountHousehold where HouseholdId = @Household", s));
        Assert.Equal(1, await Count(conn, "select count(*) from dbo.Account where Id = @Owner", s));
    }

    [SqlFact]
    public async Task A_household_with_books_is_left_alone_and_keeps_its_owner()
    {
        await using var conn = new SqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        var s = await SeedAsync(conn);
        await conn.ExecuteAsync("""
            insert dbo.Work (Id, Title) values (@Work, 'Kept book');
            insert dbo.LibraryItem (Id, HouseholdId, LibraryId, WorkId, Title) values (@Item, @Household, @Library, @Work, 'Kept book');
            """, s);

        var store = new HouseholdDeleteStore(new SqlConnectionFactory(fixture.ConnectionString));
        Assert.Equal(HouseholdDeleteOutcome.HasBooks, await store.DeleteIfEmptyAsync(s.Household, default));
        Assert.Equal(HouseholdDeleteOutcome.NotFound, await store.DeleteIfEmptyAsync(Guid.NewGuid(), default));

        Assert.Equal(1, await Count(conn, "select count(*) from dbo.Household where Id = @Household", s));
        Assert.Equal("Owner", await conn.ExecuteScalarAsync<string>(
            "select Role from dbo.AccountHousehold where AccountId = @Owner and HouseholdId = @Household", s));
        Assert.Equal(1, await Count(conn, "select count(*) from dbo.LibraryMember where AccountId = @Owner", s));
        Assert.Equal(2, await Count(conn, "select count(*) from dbo.AccountInvitation where HouseholdId = @Household", s));
    }
}
