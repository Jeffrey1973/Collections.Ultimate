using System.Data;
using CollectionsUltimate.Infrastructure.Sql;
using Dapper;
using Microsoft.Data.SqlClient;

namespace CollectionsUltimate.Api.Security;

/// <summary>
/// Lets one request at a time link a given book record (work) onto a shelf. Without it, two
/// households could both see a book that nobody holds yet, both pass the check, and both add it,
/// giving each access to the other's record. The lock is a SQL Server application lock held by
/// its own connection until disposed, so the second request checks again after the first has saved.
/// </summary>
public sealed class WorkAttachLock(SqlConnectionFactory db)
{
    /// <summary>The held lock, or null when it couldn't be taken within <paramref name="timeout"/>.</summary>
    public async Task<IAsyncDisposable?> AcquireAsync(Guid workId, TimeSpan timeout, CancellationToken ct)
    {
        var conn = (SqlConnection)db.Create();
        try
        {
            await conn.OpenAsync(ct);
            var p = new DynamicParameters();
            p.Add("Resource", $"attach-work:{workId:N}");
            p.Add("LockMode", "Exclusive");
            p.Add("LockOwner", "Session");
            p.Add("LockTimeout", (int)timeout.TotalMilliseconds);
            p.Add("Result", dbType: DbType.Int32, direction: ParameterDirection.ReturnValue);
            await conn.ExecuteAsync(new CommandDefinition(
                "sp_getapplock", p, commandType: CommandType.StoredProcedure, cancellationToken: ct));

            if (p.Get<int>("Result") < 0)
            {
                await conn.DisposeAsync();
                return null;
            }
            return new Held(conn);
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }

    /// <summary>Closing the connection releases a session-owned application lock.</summary>
    private sealed class Held(SqlConnection conn) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => conn.DisposeAsync();
    }
}
