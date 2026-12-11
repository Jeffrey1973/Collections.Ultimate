using CollectionsUltimate.Infrastructure.Sql;
using Dapper;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace CollectionsUltimate.Api.Plans;

/// <summary>Plan settings, from the Plans section (env Plans__FreeBookLimit).</summary>
public sealed class PlanOptions
{
    public const string SectionName = "Plans";

    /// <summary>How many books a household on the Free plan can keep.</summary>
    public int FreeBookLimit { get; set; } = 100;
}

/// <summary>A household's plan as stored.</summary>
public sealed record HouseholdPlanRecord(string PlanName, string? PlanSource, DateTimeOffset? PlanExpiresUtc);

public static class PlanRules
{
    public const string Free = "Free";
    public const string Family = "Family";

    /// <summary>
    /// True while the household has a Family plan: one with no end date (complimentary)
    /// or one that hasn't ended yet. A lapsed Family plan counts as Free.
    /// </summary>
    public static bool HasFamily(HouseholdPlanRecord? plan, DateTimeOffset now) =>
        plan is not null
        && string.Equals(plan.PlanName, Family, StringComparison.OrdinalIgnoreCase)
        && (plan.PlanExpiresUtc is null || plan.PlanExpiresUtc > now);

    /// <summary>The plan the household has right now: Family or Free.</summary>
    public static string Effective(HouseholdPlanRecord? plan, DateTimeOffset now) =>
        HasFamily(plan, now) ? Family : Free;

    /// <summary>How many books the household can keep; null means no limit.</summary>
    public static int? BookLimit(HouseholdPlanRecord? plan, DateTimeOffset now, int freeLimit) =>
        HasFamily(plan, now) ? null : freeLimit;

    /// <summary>
    /// Whether a book with this status counts toward the limit. Books marked Previously Owned
    /// or Deleted don't, the same split the library list uses.
    /// </summary>
    public static bool CountsTowardLimit(string? status) =>
        !string.Equals(status, "Previously Owned", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(status, "Deleted", StringComparison.OrdinalIgnoreCase);
}

public interface IHouseholdPlanStore
{
    /// <summary>The household's stored plan, or null if there is no such household.</summary>
    Task<HouseholdPlanRecord?> GetAsync(Guid householdId, CancellationToken ct);

    /// <summary>Books that count toward the limit: every book except Previously Owned and Deleted ones.</summary>
    Task<int> CountBooksAsync(Guid householdId, CancellationToken ct);
}

public sealed class HouseholdPlanStore(SqlConnectionFactory db) : IHouseholdPlanStore
{
    public async Task<HouseholdPlanRecord?> GetAsync(Guid householdId, CancellationToken ct)
    {
        using var conn = db.Create();
        return await conn.QuerySingleOrDefaultAsync<HouseholdPlanRecord>(new CommandDefinition("""
            select PlanName, PlanSource, PlanExpiresUtc from dbo.Household where Id = @HouseholdId;
            """, new { HouseholdId = householdId }, cancellationToken: ct));
    }

    public async Task<int> CountBooksAsync(Guid householdId, CancellationToken ct)
    {
        using var conn = db.Create();
        return await conn.ExecuteScalarAsync<int>(new CommandDefinition("""
            select count(*) from dbo.LibraryItem
            where HouseholdId = @HouseholdId
              and (Status is null or Status not in (N'Previously Owned', N'Deleted'));
            """, new { HouseholdId = householdId }, cancellationToken: ct));
    }
}

/// <summary>
/// Accounts that were on the app before plans began (Account.ComplimentaryFamily, migration 0032)
/// get a complimentary Family plan on every household they create.
/// </summary>
public sealed class ComplimentaryPlanGrant(SqlConnectionFactory db)
{
    /// <summary>Call right after the account creates the household. Does nothing for other accounts.</summary>
    public async Task ApplyAsync(Guid creatorAccountId, Guid householdId, CancellationToken ct)
    {
        using var conn = db.Create();
        await conn.ExecuteAsync(new CommandDefinition("""
            update dbo.Household
            set PlanName = N'Family', PlanSource = N'Complimentary', PlanExpiresUtc = null
            where Id = @HouseholdId
              and exists (select 1 from dbo.Account where Id = @AccountId and ComplimentaryFamily = 1);
            """, new { HouseholdId = householdId, AccountId = creatorAccountId }, cancellationToken: ct));
    }
}

/// <summary>The household's plan and how much of it is used, as the app shows it.</summary>
public sealed record HouseholdPlanSummary(string Plan, string? Source, DateTimeOffset? ExpiresUtc, int? BookLimit, int Books);

/// <summary>Checks the free book limit before a book is added or brought back.</summary>
public sealed class BookLimitGuard(IHouseholdPlanStore store, IOptions<PlanOptions> options, TimeProvider clock)
{
    public const string LimitReachedCode = "book_limit_reached";

    public async Task<HouseholdPlanSummary?> SummarizeAsync(Guid householdId, CancellationToken ct)
    {
        var plan = await store.GetAsync(householdId, ct);
        if (plan is null) return null;
        var now = clock.GetUtcNow();
        var family = PlanRules.HasFamily(plan, now);
        var books = await store.CountBooksAsync(householdId, ct);
        return new HouseholdPlanSummary(
            PlanRules.Effective(plan, now),
            family ? plan.PlanSource : null,
            family ? plan.PlanExpiresUtc : null,
            PlanRules.BookLimit(plan, now, options.Value.FreeBookLimit),
            books);
    }

    /// <summary>
    /// Null when the household has room for one more book; otherwise the answer to send back.
    /// Two books added at the same moment can both pass at the last free place, which can
    /// leave a free household one book over; that is accepted rather than locking every add.
    /// </summary>
    public async Task<IResult?> CheckRoomAsync(Guid householdId, CancellationToken ct)
    {
        var plan = await store.GetAsync(householdId, ct);
        var limit = PlanRules.BookLimit(plan, clock.GetUtcNow(), options.Value.FreeBookLimit);
        if (limit is null) return null;
        var books = await store.CountBooksAsync(householdId, ct);
        return books < limit ? null : LimitReached(limit.Value);
    }

    public static IResult LimitReached(int limit) => Results.Json(new
    {
        error = $"This library is full. The free plan holds up to {limit} books, and the Family plan, which has no limit, is coming soon.",
        code = LimitReachedCode,
        limit,
    }, statusCode: StatusCodes.Status402PaymentRequired);
}

public static class HouseholdPlanEndpoints
{
    public static IServiceCollection AddHouseholdPlans(this IServiceCollection services, IConfiguration config)
    {
        services.Configure<PlanOptions>(config.GetSection(PlanOptions.SectionName));
        services.AddScoped<IHouseholdPlanStore, HouseholdPlanStore>();
        services.AddScoped<BookLimitGuard>();
        services.AddScoped<ComplimentaryPlanGrant>();
        services.TryAddSingleton(TimeProvider.System);
        return services;
    }

    /// <summary>
    /// GET /api/households/{householdId}/plan: any member can see the plan and how many books
    /// count toward its limit.
    /// </summary>
    public static IEndpointRouteBuilder MapHouseholdPlans(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/households/{householdId:guid}/plan", async (
            Guid householdId,
            BookLimitGuard guard,
            CancellationToken ct) =>
        {
            var summary = await guard.SummarizeAsync(householdId, ct);
            return summary is null ? Results.NotFound() : Results.Ok(summary);
        }).RequireAuthorization();
        return app;
    }
}
