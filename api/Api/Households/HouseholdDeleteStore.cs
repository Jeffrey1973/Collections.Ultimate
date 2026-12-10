using CollectionsUltimate.Infrastructure.Sql;
using Dapper;

namespace CollectionsUltimate.Api.Households;

public enum HouseholdDeleteOutcome
{
    Deleted,
    NotFound,
    HasBooks,
}

public interface IHouseholdDeleteStore
{
    /// <summary>
    /// Deletes a household that holds no books, with its members, libraries, shelves, categories,
    /// tags, imports and invite links, all in one transaction. A household with books is left as it is.
    /// </summary>
    Task<HouseholdDeleteOutcome> DeleteIfEmptyAsync(Guid householdId, CancellationToken ct);
}

public sealed class HouseholdDeleteStore(SqlConnectionFactory db) : IHouseholdDeleteStore
{
    public async Task<HouseholdDeleteOutcome> DeleteIfEmptyAsync(Guid householdId, CancellationToken ct)
    {
        using var conn = db.Create();
        var outcome = await conn.QuerySingleAsync<string>(new CommandDefinition(Sql,
            new { HouseholdId = householdId }, cancellationToken: ct));
        return Enum.Parse<HouseholdDeleteOutcome>(outcome);
    }

    // Everything happens or nothing does, so a failure can't leave the household with no members.
    internal const string Sql = """
        set nocount on;
        set xact_abort on;

        begin transaction;

        if not exists (select 1 from dbo.Household with (updlock, holdlock) where Id = @HouseholdId)
        begin
            commit transaction;
            select 'NotFound';
            return;
        end

        if exists (select 1 from dbo.LibraryItem where HouseholdId = @HouseholdId)
        begin
            commit transaction;
            select 'HasBooks';
            return;
        end

        delete wt from dbo.WorkTag wt join dbo.Tag t on t.Id = wt.TagId where t.HouseholdId = @HouseholdId;
        delete from dbo.Tag where HouseholdId = @HouseholdId;
        delete r from dbo.ImportRow r join dbo.ImportBatch b on b.Id = r.BatchId where b.HouseholdId = @HouseholdId;
        delete from dbo.ImportBatch where HouseholdId = @HouseholdId;
        delete from dbo.HouseholdLocation where HouseholdId = @HouseholdId;
        delete from dbo.HouseholdCategory where HouseholdId = @HouseholdId;
        delete lm from dbo.LibraryMember lm join dbo.Library l on l.Id = lm.LibraryId where l.HouseholdId = @HouseholdId;
        delete from dbo.Library where HouseholdId = @HouseholdId;
        delete from dbo.AccountInvitation where HouseholdId = @HouseholdId;
        delete from dbo.AccountHousehold where HouseholdId = @HouseholdId;
        delete from dbo.Household where Id = @HouseholdId;

        commit transaction;
        select 'Deleted';
        """;
}
