using CollectionsUltimate.Api.Plans;
using CollectionsUltimate.Infrastructure.Sql;
using Dapper;
using Microsoft.Data.SqlClient;
using Xunit;

namespace CollectionsUltimate.Api.Tests;

/// <summary>The plan columns from migration 0031 and the book count, on a real SQL Server.</summary>
public class HouseholdPlanSqlTests(SqlDatabaseFixture fixture) : IClassFixture<SqlDatabaseFixture>
{
    [SqlFact]
    public async Task New_households_start_free_and_only_owned_books_count()
    {
        var household = Guid.NewGuid();
        var library = Guid.NewGuid();
        await using (var conn = new SqlConnection(fixture.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync("""
                insert dbo.Household (Id, Name) values (@household, 'New home');
                insert dbo.Library (Id, HouseholdId, Name, IsDefault) values (@library, @household, 'Main', 1);
                """, new { household, library });
            foreach (var status in new string?[] { null, "", "Owned", "On Loan", "Previously Owned", "Deleted" })
            {
                var work = Guid.NewGuid();
                await conn.ExecuteAsync("""
                    insert dbo.Work (Id, Title) values (@work, 'A book');
                    insert dbo.LibraryItem (Id, HouseholdId, LibraryId, WorkId, Title, Status)
                        values (newid(), @household, @library, @work, 'A book', @status);
                    """, new { work, household, library, status });
            }
        }

        var store = new HouseholdPlanStore(new SqlConnectionFactory(fixture.ConnectionString));
        Assert.Equal(new HouseholdPlanRecord("Free", null, null), await store.GetAsync(household, CancellationToken.None));
        Assert.Equal(4, await store.CountBooksAsync(household, CancellationToken.None));
        Assert.Null(await store.GetAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [SqlFact]
    public async Task Running_the_migration_again_gives_no_new_household_a_free_family_plan()
    {
        var household = Guid.NewGuid();
        await using var conn = new SqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync("insert dbo.Household (Id, Name) values (@household, 'Later home');", new { household });

        var script = await File.ReadAllTextAsync(Path.Combine(FindMigrations(), "0031_household_plan.sql"));
        foreach (var batch in System.Text.RegularExpressions.Regex.Split(script, @"^\s*GO\s*;?\s*$",
                     System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(batch)) await conn.ExecuteAsync(batch);
        }

        var plan = await conn.QuerySingleAsync<string>("select PlanName from dbo.Household where Id = @household", new { household });
        Assert.Equal("Free", plan);
    }

    [SqlFact]
    public async Task Households_made_by_accounts_from_before_plans_start_on_a_complimentary_family_plan()
    {
        var earlyAccount = Guid.NewGuid();
        var newAccount = Guid.NewGuid();
        var earlyHome = Guid.NewGuid();
        var newHome = Guid.NewGuid();
        await using var conn = new SqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync("""
            insert dbo.Account (Id, DisplayName, ComplimentaryFamily) values (@earlyAccount, 'Early', 1);
            insert dbo.Account (Id, DisplayName) values (@newAccount, 'New');
            insert dbo.Household (Id, Name) values (@earlyHome, 'Early home'), (@newHome, 'New home');
            """, new { earlyAccount, newAccount, earlyHome, newHome });

        var grant = new ComplimentaryPlanGrant(new SqlConnectionFactory(fixture.ConnectionString));
        await grant.ApplyAsync(earlyAccount, earlyHome, CancellationToken.None);
        await grant.ApplyAsync(newAccount, newHome, CancellationToken.None);

        var store = new HouseholdPlanStore(new SqlConnectionFactory(fixture.ConnectionString));
        Assert.Equal(new HouseholdPlanRecord("Family", "Complimentary", null), await store.GetAsync(earlyHome, CancellationToken.None));
        Assert.Equal(new HouseholdPlanRecord("Free", null, null), await store.GetAsync(newHome, CancellationToken.None));
    }

    [SqlFact]
    public async Task Running_0032_again_marks_no_new_account()
    {
        var account = Guid.NewGuid();
        await using var conn = new SqlConnection(fixture.ConnectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync("insert dbo.Account (Id, DisplayName) values (@account, 'Later');", new { account });

        await RunMigrationAsync(conn, "0032_account_complimentary_family.sql");

        var marked = await conn.QuerySingleAsync<bool>("select ComplimentaryFamily from dbo.Account where Id = @account", new { account });
        Assert.False(marked);
    }

    private static async Task RunMigrationAsync(SqlConnection conn, string file)
    {
        var script = await File.ReadAllTextAsync(Path.Combine(FindMigrations(), file));
        foreach (var batch in System.Text.RegularExpressions.Regex.Split(script, @"^\s*GO\s*;?\s*$",
                     System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(batch)) await conn.ExecuteAsync(batch);
        }
    }

    private static string FindMigrations()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "api", "Db", "migrations");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("api/Db/migrations not found");
    }
}
