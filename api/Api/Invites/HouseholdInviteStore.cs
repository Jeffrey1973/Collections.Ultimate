using CollectionsUltimate.Infrastructure.Sql;
using Dapper;

namespace CollectionsUltimate.Api.Invites;

public sealed record PendingInvite(Guid Id, string Role, DateTimeOffset CreatedUtc, DateTimeOffset ExpiresUtc, string? InvitedBy);

public sealed record InvitePreview(
    Guid HouseholdId,
    string HouseholdName,
    string Role,
    string? InvitedBy,
    DateTimeOffset ExpiresUtc,
    bool Used);

public enum InviteAcceptOutcome
{
    Joined,
    AlreadyMember,
    NotFound,
    Expired,
    Used,
}

public sealed record InviteAcceptResult(InviteAcceptOutcome Outcome, Guid? HouseholdId, string? Role);

public interface IHouseholdInviteStore
{
    Task<Guid?> FindAccountIdAsync(string auth0Sub, CancellationToken ct);
    Task<Guid> CreateAsync(Guid householdId, Guid invitedBy, string role, string tokenHash, DateTimeOffset expiresUtc, CancellationToken ct);
    Task<IReadOnlyList<PendingInvite>> ListPendingAsync(Guid householdId, DateTimeOffset now, CancellationToken ct);
    /// <returns>False when there was no unused invite with that id in the household.</returns>
    Task<bool> CancelAsync(Guid householdId, Guid inviteId, CancellationToken ct);
    Task<InvitePreview?> PreviewAsync(string tokenHash, CancellationToken ct);
    /// <summary>
    /// Joins the account to the invite's household, in every library of it, with the invite's role,
    /// and marks the invite used. One transaction; the invite row is locked so it can only be used once.
    /// </summary>
    Task<InviteAcceptResult> AcceptAsync(string tokenHash, Guid accountId, DateTimeOffset now, CancellationToken ct);
}

public sealed class HouseholdInviteStore(SqlConnectionFactory db) : IHouseholdInviteStore
{
    public async Task<Guid?> FindAccountIdAsync(string auth0Sub, CancellationToken ct)
    {
        using var conn = db.Create();
        return await conn.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
            "select top 1 Id from dbo.Account where Auth0Sub = @Sub;", new { Sub = auth0Sub }, cancellationToken: ct));
    }

    public async Task<Guid> CreateAsync(Guid householdId, Guid invitedBy, string role, string tokenHash, DateTimeOffset expiresUtc, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        using var conn = db.Create();
        await conn.ExecuteAsync(new CommandDefinition("""
            insert dbo.AccountInvitation (Id, Token, Email, InvitedByAccountId, HouseholdId, Role, ExpiresUtc)
            values (@Id, @Token, null, @InvitedBy, @HouseholdId, @Role, @ExpiresUtc);
            """, new { Id = id, Token = tokenHash, InvitedBy = invitedBy, HouseholdId = householdId, Role = role, ExpiresUtc = expiresUtc },
            cancellationToken: ct));
        return id;
    }

    public async Task<IReadOnlyList<PendingInvite>> ListPendingAsync(Guid householdId, DateTimeOffset now, CancellationToken ct)
    {
        using var conn = db.Create();
        var rows = await conn.QueryAsync<PendingInvite>(new CommandDefinition("""
            select i.Id, i.Role, i.CreatedUtc, i.ExpiresUtc, a.DisplayName as InvitedBy
            from dbo.AccountInvitation i
            left join dbo.Account a on a.Id = i.InvitedByAccountId
            where i.HouseholdId = @HouseholdId
              and i.Role is not null
              and i.AcceptedUtc is null
              and i.ExpiresUtc > @Now
            order by i.CreatedUtc desc;
            """, new { HouseholdId = householdId, Now = now }, cancellationToken: ct));
        return rows.ToList();
    }

    public async Task<bool> CancelAsync(Guid householdId, Guid inviteId, CancellationToken ct)
    {
        using var conn = db.Create();
        var deleted = await conn.ExecuteAsync(new CommandDefinition("""
            delete from dbo.AccountInvitation
            where Id = @Id and HouseholdId = @HouseholdId and Role is not null and AcceptedUtc is null;
            """, new { Id = inviteId, HouseholdId = householdId }, cancellationToken: ct));
        return deleted > 0;
    }

    public async Task<InvitePreview?> PreviewAsync(string tokenHash, CancellationToken ct)
    {
        using var conn = db.Create();
        return await conn.QuerySingleOrDefaultAsync<InvitePreview>(new CommandDefinition("""
            select i.HouseholdId, h.Name as HouseholdName, i.Role, a.DisplayName as InvitedBy, i.ExpiresUtc,
                   cast(case when i.AcceptedUtc is null then 0 else 1 end as bit) as Used
            from dbo.AccountInvitation i
            join dbo.Household h on h.Id = i.HouseholdId
            left join dbo.Account a on a.Id = i.InvitedByAccountId
            where i.Token = @Token and i.Role is not null;
            """, new { Token = tokenHash }, cancellationToken: ct));
    }

    public async Task<InviteAcceptResult> AcceptAsync(string tokenHash, Guid accountId, DateTimeOffset now, CancellationToken ct)
    {
        using var conn = db.Create();
        var row = await conn.QuerySingleAsync<AcceptRow>(new CommandDefinition(AcceptSql,
            new { Token = tokenHash, AccountId = accountId, Now = now }, cancellationToken: ct));
        var outcome = Enum.Parse<InviteAcceptOutcome>(row.Outcome);
        return new InviteAcceptResult(outcome, row.HouseholdId, row.Role);
    }

    private sealed record AcceptRow(string Outcome, Guid? HouseholdId, string? Role);

    internal const string AcceptSql = """
        set nocount on;
        set xact_abort on;

        declare @InviteId uniqueidentifier, @HouseholdId uniqueidentifier, @Role nvarchar(40),
                @Expires datetimeoffset, @AcceptedUtc datetimeoffset, @Outcome varchar(20);

        begin transaction;

        -- Lock the invite so two people opening the same link can't both use it.
        select @InviteId = Id, @HouseholdId = HouseholdId, @Role = Role,
               @Expires = ExpiresUtc, @AcceptedUtc = AcceptedUtc
        from dbo.AccountInvitation with (updlock, holdlock)
        where Token = @Token and Role is not null;

        if @InviteId is null or @HouseholdId is null
            set @Outcome = 'NotFound';
        -- Also lock the membership key, so two different links opened at once by the same person
        -- can't both pass this check.
        else if exists (select 1 from dbo.AccountHousehold with (updlock, holdlock)
                        where AccountId = @AccountId and HouseholdId = @HouseholdId)
            set @Outcome = 'AlreadyMember';   -- leave the link unused for whoever it was meant for
        else if @AcceptedUtc is not null
            set @Outcome = 'Used';
        else if @Expires <= @Now
            set @Outcome = 'Expired';
        else
        begin
            insert dbo.AccountHousehold (AccountId, HouseholdId, Role, CreatedUtc)
            values (@AccountId, @HouseholdId, @Role, @Now);

            -- Same access in every library of the household (as migration 0028 set up for members).
            update lm set Role = @Role
            from dbo.LibraryMember lm
            join dbo.Library l on l.Id = lm.LibraryId
            where l.HouseholdId = @HouseholdId and lm.AccountId = @AccountId;

            insert dbo.LibraryMember (LibraryId, AccountId, Role)
            select l.Id, @AccountId, @Role
            from dbo.Library l
            where l.HouseholdId = @HouseholdId
              and not exists (select 1 from dbo.LibraryMember lm where lm.LibraryId = l.Id and lm.AccountId = @AccountId);

            update dbo.AccountInvitation
            set AcceptedUtc = @Now, AcceptedAccountId = @AccountId
            where Id = @InviteId;

            set @Outcome = 'Joined';
        end

        commit transaction;

        select @Outcome as Outcome,
               case when @Outcome in ('Joined', 'AlreadyMember') then @HouseholdId end as HouseholdId,
               case when @Outcome = 'Joined' then @Role end as Role;
        """;
}
