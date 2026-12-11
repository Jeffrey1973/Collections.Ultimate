using CollectionsUltimate.Api.Security;
using CollectionsUltimate.Infrastructure.Sql;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

/// <summary>Only one request at a time may link a given book. Runs when CU_TEST_SQL is set.</summary>
public class WorkAttachLockSqlTests(SqlDatabaseFixture fixture) : IClassFixture<SqlDatabaseFixture>
{
    [SqlFact]
    public async Task Second_request_for_the_same_book_waits_for_the_first()
    {
        var locks = new WorkAttachLock(new SqlConnectionFactory(fixture.ConnectionString));
        var work = Guid.NewGuid();

        var first = await locks.AcquireAsync(work, TimeSpan.FromSeconds(5), default);
        Assert.NotNull(first);

        // While the first holds it, a second can't get it.
        Assert.Null(await locks.AcquireAsync(work, TimeSpan.FromMilliseconds(200), default));

        // A different book isn't blocked.
        await using (var other = await locks.AcquireAsync(Guid.NewGuid(), TimeSpan.FromSeconds(5), default))
            Assert.NotNull(other);

        await first!.DisposeAsync();
        await using var second = await locks.AcquireAsync(work, TimeSpan.FromSeconds(5), default);
        Assert.NotNull(second);
    }
}
