using CollectionsUltimate.Api.Invites;
using CollectionsUltimate.Infrastructure.Sql;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

/// <summary>Invite links against a real SQL Server (runs when CU_TEST_SQL is set).</summary>
public class HouseholdInviteStoreSqlTests(SqlDatabaseFixture fixture) : IClassFixture<SqlDatabaseFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private sealed record Seed(Guid Owner, Guid Joiner, Guid Other, Guid Household, Guid MainLib, Guid SecondLib);

    private async Task<Seed> SeedAsync(SqlConnection conn)
    {
        var s = new Seed(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await conn.ExecuteAsync("""
            insert dbo.Account (Id, DisplayName, Email, Auth0Sub) values
                (@Owner, 'Jeff', null, 'auth0|o-' + cast(@Owner as nvarchar(36))),
                (@Joiner, 'Daniel', null, 'auth0|j-' + cast(@Joiner as nvarchar(36))),
                (@Other, 'Someone', null, 'auth0|x-' + cast(@Other as nvarchar(36)));
            insert dbo.Household (Id, Name) values (@Household, 'Family books');
            insert dbo.AccountHousehold (AccountId, HouseholdId, Role, CreatedUtc) values (@Owner, @Household, 'Owner', '2025-01-01');
            insert dbo.Library (Id, HouseholdId, Name, IsDefault) values
                (@MainLib, @Household, 'Main Library', 1), (@SecondLib, @Household, 'Comics', 0);
            insert dbo.LibraryMember (LibraryId, AccountId, Role) values (@MainLib, @Owner, 'Owner'), (@SecondLib, @Owner, 'Owner');
            """, s);
        return s;
    }

    private HouseholdInviteStore Store() => new(new SqlConnectionFactory(fixture.ConnectionString));

    [SqlFact]
    public async Task A_link_joins_the_household_and_every_library_once()
    {
        await using var conn = new SqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        var s = await SeedAsync(conn);
        var store = Store();
        var hash = InviteToken.Hash(InviteToken.Create());
        var inviteId = await store.CreateAsync(s.Household, s.Owner, "ReadOnly", hash, Now.AddDays(7), default);

        var pending = await store.ListPendingAsync(s.Household, Now, default);
        Assert.Equal(inviteId, Assert.Single(pending).Id);

        var preview = await store.PreviewAsync(hash, default);
        Assert.NotNull(preview);
        Assert.Equal("Family books", preview!.HouseholdName);
        Assert.Equal("Jeff", preview.InvitedBy);
        Assert.False(preview.Used);

        var joined = await store.AcceptAsync(hash, s.Joiner, Now, default);
        Assert.Equal(InviteAcceptOutcome.Joined, joined.Outcome);
        Assert.Equal(s.Household, joined.HouseholdId);

        Assert.Equal("ReadOnly", await conn.ExecuteScalarAsync<string>(
            "select Role from dbo.AccountHousehold where AccountId = @Joiner and HouseholdId = @Household", s));
        Assert.Equal(2, await conn.ExecuteScalarAsync<int>(
            "select count(*) from dbo.LibraryMember where AccountId = @Joiner and Role = 'ReadOnly'", s));
        Assert.Empty(await store.ListPendingAsync(s.Household, Now, default));
        Assert.True((await store.PreviewAsync(hash, default))!.Used);

        // Used once: someone else can't reuse it, and the joiner opening it again is told they're in.
        Assert.Equal(InviteAcceptOutcome.Used, (await store.AcceptAsync(hash, s.Other, Now, default)).Outcome);
        Assert.Equal(InviteAcceptOutcome.AlreadyMember, (await store.AcceptAsync(hash, s.Joiner, Now, default)).Outcome);
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
            "select count(*) from dbo.AccountHousehold where AccountId = @Other", s));
        // The owner's own membership is untouched.
        Assert.Equal("Owner", await conn.ExecuteScalarAsync<string>(
            "select Role from dbo.AccountHousehold where AccountId = @Owner and HouseholdId = @Household", s));
    }

    [SqlFact]
    public async Task Expired_cancelled_and_unknown_links_do_nothing()
    {
        await using var conn = new SqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        var s = await SeedAsync(conn);
        var store = Store();

        var expired = InviteToken.Hash(InviteToken.Create());
        await store.CreateAsync(s.Household, s.Owner, "Member", expired, Now.AddMinutes(-1), default);
        Assert.Equal(InviteAcceptOutcome.Expired, (await store.AcceptAsync(expired, s.Joiner, Now, default)).Outcome);
        Assert.Empty(await store.ListPendingAsync(s.Household, Now, default));

        var cancelled = InviteToken.Hash(InviteToken.Create());
        var id = await store.CreateAsync(s.Household, s.Owner, "Member", cancelled, Now.AddDays(7), default);
        Assert.False(await store.CancelAsync(Guid.NewGuid(), id, default)); // wrong household
        Assert.True(await store.CancelAsync(s.Household, id, default));
        Assert.Equal(InviteAcceptOutcome.NotFound, (await store.AcceptAsync(cancelled, s.Joiner, Now, default)).Outcome);

        Assert.Equal(InviteAcceptOutcome.NotFound,
            (await store.AcceptAsync(InviteToken.Hash(InviteToken.Create()), s.Joiner, Now, default)).Outcome);
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
            "select count(*) from dbo.AccountHousehold where AccountId = @Joiner", s));
    }
}
