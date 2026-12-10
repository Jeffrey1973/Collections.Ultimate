using CollectionsUltimate.Infrastructure.Sql;
using Dapper;

namespace CollectionsUltimate.Api.Accounts;

/// <summary>What was removed, so the caller can clean up files and the search index.</summary>
public sealed record AccountDeletionResult(
    int HouseholdsDeleted,
    IReadOnlyList<Guid> ItemIds,
    IReadOnlyList<string> CoverUrls);

public interface IAccountDeletionStore
{
    Task<Guid?> FindAccountIdAsync(string auth0Sub, CancellationToken ct);

    /// <summary>
    /// Deletes the account in one transaction. Households where it is the only member are
    /// deleted with all their books, libraries, tags, locations, categories and imports.
    /// In shared households the books stay with the household, the account's membership is
    /// removed, and another member becomes Owner if the account was the only one.
    /// </summary>
    Task<AccountDeletionResult> DeleteAccountAsync(Guid accountId, CancellationToken ct);
}

public sealed class AccountDeletionStore(SqlConnectionFactory db) : IAccountDeletionStore
{
    public async Task<Guid?> FindAccountIdAsync(string auth0Sub, CancellationToken ct)
    {
        const string sql = "select top 1 Id from dbo.Account where Auth0Sub = @Sub;";
        using var conn = db.Create();
        return await conn.QuerySingleOrDefaultAsync<Guid?>(
            new CommandDefinition(sql, new { Sub = auth0Sub }, cancellationToken: ct));
    }

    public async Task<AccountDeletionResult> DeleteAccountAsync(Guid accountId, CancellationToken ct)
    {
        using var conn = db.Create();
        using var results = await conn.QueryMultipleAsync(
            new CommandDefinition(DeleteSql, new { AccountId = accountId }, cancellationToken: ct, commandTimeout: 300));

        var households = await results.ReadSingleAsync<int>();
        var itemIds = (await results.ReadAsync<Guid>()).ToList();
        var covers = (await results.ReadAsync<string>()).Distinct(StringComparer.Ordinal).ToList();
        return new AccountDeletionResult(households, itemIds, covers);
    }

    internal const string DeleteSql = """
        set nocount on;
        set xact_abort on;

        create table #H (Id uniqueidentifier primary key);      -- households only this account belongs to
        create table #I (Id uniqueidentifier primary key);      -- their books
        create table #W (Id uniqueidentifier primary key);      -- works those books used
        create table #E (Id uniqueidentifier primary key);      -- editions those books used
        create table #Covers (Url nvarchar(max) not null);

        begin transaction;

        -- Hold the membership rows of every household this account is in until commit, so a
        -- join or another deletion in one of them waits instead of racing this one.
        create table #Mine (Id uniqueidentifier primary key);
        insert #Mine (Id)
        select HouseholdId from dbo.AccountHousehold with (updlock, holdlock)
        where AccountId = @AccountId;

        declare @locked int;
        select @locked = count(*)
        from dbo.AccountHousehold ah with (updlock, holdlock)
        join #Mine m on m.Id = ah.HouseholdId;

        insert #H (Id)
        select m.Id
        from #Mine m
        where not exists (select 1 from dbo.AccountHousehold o
                          where o.HouseholdId = m.Id and o.AccountId <> @AccountId);

        insert #I (Id)
        select i.Id from dbo.LibraryItem i join #H h on h.Id = i.HouseholdId;

        insert #Covers (Url)
        select i.CustomCoverUrl from dbo.LibraryItem i join #I x on x.Id = i.Id
        where i.CustomCoverUrl is not null;

        insert #W (Id)
        select distinct i.WorkId from dbo.LibraryItem i join #I x on x.Id = i.Id;

        insert #E (Id)
        select distinct i.EditionId from dbo.LibraryItem i join #I x on x.Id = i.Id
        where i.EditionId is not null;

        insert #E (Id)
        select e.Id from dbo.Edition e join #W w on w.Id = e.WorkId
        where not exists (select 1 from #E x where x.Id = e.Id);

        -- Books (their history rows go with them)
        delete ev from dbo.ItemEvent ev join #I x on x.Id = ev.ItemId;
        delete i from dbo.LibraryItem i join #I x on x.Id = i.Id;

        -- Keep any work or edition still on someone else's shelf
        delete w from #W w where exists (select 1 from dbo.LibraryItem i where i.WorkId = w.Id);
        delete e from #E e where exists (select 1 from dbo.LibraryItem i where i.EditionId = e.Id);

        insert #Covers (Url)
        select ed.CoverImageUrl from dbo.Edition ed join #E e on e.Id = ed.Id
        where ed.CoverImageUrl is not null;

        insert #Covers (Url)
        select img.Url from dbo.EditionImage img join #E e on e.Id = img.EditionId;

        delete img from dbo.EditionImage img join #E e on e.Id = img.EditionId;
        delete ei from dbo.EditionIdentifier ei join #E e on e.Id = ei.EditionId;
        delete ed from dbo.Edition ed join #E e on e.Id = ed.Id;

        -- A work goes only when none of its editions is left
        delete w from #W w where exists (select 1 from dbo.Edition ed where ed.WorkId = w.Id);

        delete x from dbo.WorkContributor x join #W w on w.Id = x.WorkId;
        delete x from dbo.WorkSubject x join #W w on w.Id = x.WorkId;
        delete x from dbo.WorkSeries x join #W w on w.Id = x.WorkId;
        delete x from dbo.WorkTag x join #W w on w.Id = x.WorkId;
        delete x from dbo.Work x join #W w on w.Id = x.Id;

        -- Everything else the household owned
        delete wt from dbo.WorkTag wt join dbo.Tag t on t.Id = wt.TagId join #H h on h.Id = t.HouseholdId;
        delete t from dbo.Tag t join #H h on h.Id = t.HouseholdId;
        delete r from dbo.ImportRow r join dbo.ImportBatch b on b.Id = r.BatchId join #H h on h.Id = b.HouseholdId;
        delete b from dbo.ImportBatch b join #H h on h.Id = b.HouseholdId;
        delete x from dbo.HouseholdLocation x join #H h on h.Id = x.HouseholdId;
        delete x from dbo.HouseholdCategory x join #H h on h.Id = x.HouseholdId;
        delete lm from dbo.LibraryMember lm join dbo.Library l on l.Id = lm.LibraryId join #H h on h.Id = l.HouseholdId;
        delete l from dbo.Library l join #H h on h.Id = l.HouseholdId;
        delete x from dbo.AccountInvitation x join #H h on h.Id = x.HouseholdId;
        delete x from dbo.AccountHousehold x join #H h on h.Id = x.HouseholdId;
        delete x from dbo.Household x join #H h on h.Id = x.Id;

        -- Shared households: hand ownership on if this account was the only Owner
        with nextOwner as (
            select o.HouseholdId, o.AccountId,
                   row_number() over (partition by o.HouseholdId order by o.CreatedUtc, o.AccountId) as rn
            from dbo.AccountHousehold o
            join dbo.AccountHousehold me
              on me.HouseholdId = o.HouseholdId and me.AccountId = @AccountId and me.Role = 'Owner'
            where o.AccountId <> @AccountId
              and not exists (select 1 from dbo.AccountHousehold x
                              where x.HouseholdId = o.HouseholdId and x.AccountId <> @AccountId and x.Role = 'Owner')
        )
        update ah set Role = 'Owner'
        from dbo.AccountHousehold ah
        join nextOwner n on n.HouseholdId = ah.HouseholdId and n.AccountId = ah.AccountId
        where n.rn = 1;

        with nextLibraryOwner as (
            select o.LibraryId, o.AccountId,
                   row_number() over (partition by o.LibraryId order by o.CreatedUtc, o.AccountId) as rn
            from dbo.LibraryMember o
            join dbo.LibraryMember me
              on me.LibraryId = o.LibraryId and me.AccountId = @AccountId and me.Role = 'Owner'
            where o.AccountId <> @AccountId
              and not exists (select 1 from dbo.LibraryMember x
                              where x.LibraryId = o.LibraryId and x.AccountId <> @AccountId and x.Role = 'Owner')
        )
        update lm set Role = 'Owner'
        from dbo.LibraryMember lm
        join nextLibraryOwner n on n.LibraryId = lm.LibraryId and n.AccountId = lm.AccountId
        where n.rn = 1;

        -- Libraries in shared households that only this account was a member of:
        -- make a remaining household member (Owner first, then longest-standing) their Owner
        with orphanLibrary as (
            select l.Id as LibraryId, ah.AccountId,
                   row_number() over (partition by l.Id
                                      order by case when ah.Role = 'Owner' then 0 else 1 end, ah.CreatedUtc, ah.AccountId) as rn
            from dbo.Library l
            join dbo.LibraryMember me on me.LibraryId = l.Id and me.AccountId = @AccountId
            join dbo.AccountHousehold ah on ah.HouseholdId = l.HouseholdId and ah.AccountId <> @AccountId
            where not exists (select 1 from dbo.LibraryMember x
                              where x.LibraryId = l.Id and x.AccountId <> @AccountId)
        )
        insert dbo.LibraryMember (LibraryId, AccountId, Role)
        select LibraryId, AccountId, 'Owner' from orphanLibrary where rn = 1;

        -- The account itself
        delete from dbo.LibraryMember where AccountId = @AccountId;
        update dbo.ItemEvent set AccountId = null where AccountId = @AccountId;
        delete from dbo.AccountInvitation where InvitedByAccountId = @AccountId and AcceptedUtc is null;
        update dbo.AccountInvitation set InvitedByAccountId = null where InvitedByAccountId = @AccountId;
        update dbo.AccountInvitation set AcceptedAccountId = null where AcceptedAccountId = @AccountId;
        delete from dbo.UserPreference where AccountId = @AccountId;
        delete from dbo.AccountCredential where AccountId = @AccountId;
        delete from dbo.AccountHousehold where AccountId = @AccountId;
        delete from dbo.Account where Id = @AccountId;

        commit transaction;

        select count(*) from #H;
        select Id from #I;
        select Url from #Covers;
        """;
}
