using System.Security.Claims;
using Microsoft.AspNetCore.Routing;

namespace CollectionsUltimate.Api.Security;

/// <summary>
/// One membership check for every household-scoped API route. It runs after authentication,
/// finds the household a request touches (directly from {householdId}, or through
/// {libraryId}, {itemId} or {batchId}), and refuses the request with 403 unless the caller
/// is a member with a high enough role. Book records ({workId}, {editionId}) belong to the
/// households that have them on a shelf, and the caller needs the role in one of those.
/// Routes under /api/accounts/{accountId} only work for the caller's own account.
/// </summary>
public sealed class HouseholdAccessMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IHouseholdAccessLookup lookup)
    {
        if (context.GetEndpoint() is not RouteEndpoint endpoint
            || context.User.Identity?.IsAuthenticated != true)
        {
            await next(context);
            return;
        }

        var pattern = endpoint.RoutePattern.RawText ?? string.Empty;
        if (!HouseholdAccessRules.Normalize(pattern).StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        var values = context.Request.RouteValues;
        var householdId = ReadGuid(values, "householdId");
        var libraryId = ReadGuid(values, "libraryId");
        var itemId = ReadGuid(values, "itemId");
        var batchId = ReadGuid(values, "batchId");
        var workId = ReadGuid(values, "workId");
        var editionId = ReadGuid(values, "editionId");
        var routeAccountId = ReadGuid(values, "accountId");
        var isAccountRoute = HouseholdAccessRules.Normalize(pattern)
            .StartsWith("/api/accounts/{accountId}", StringComparison.OrdinalIgnoreCase);

        if (householdId is null && libraryId is null && itemId is null && batchId is null
            && workId is null && editionId is null && !isAccountRoute)
        {
            await next(context); // not household-scoped
            return;
        }

        var ct = context.RequestAborted;
        var sub = context.User.FindFirstValue(ClaimTypes.NameIdentifier)
               ?? context.User.FindFirstValue("sub");
        var callerId = string.IsNullOrEmpty(sub) ? null : await lookup.GetAccountIdAsync(sub, ct);
        if (callerId is null)
        {
            await Deny(context, "Sign in again to continue.");
            return;
        }

        if (isAccountRoute && routeAccountId != callerId)
        {
            await Deny(context, "You can only view or change your own account.");
            return;
        }

        IReadOnlyList<Guid> households;
        if (householdId is not null)
        {
            households = [householdId.Value];
        }
        else if (libraryId is not null || itemId is not null || batchId is not null)
        {
            Guid? owner;
            if (libraryId is not null)
                owner = await lookup.GetLibraryHouseholdIdAsync(libraryId.Value, ct);
            else if (itemId is not null)
                owner = await lookup.GetItemHouseholdIdAsync(itemId.Value, ct);
            else
                owner = await lookup.GetImportBatchHouseholdIdAsync(batchId!.Value, ct);

            if (owner is null)
            {
                // Missing library/item/batch: the endpoint answers 404.
                await next(context);
                return;
            }
            households = [owner.Value];
        }
        else if (workId is not null || editionId is not null)
        {
            households = editionId is not null
                ? await lookup.GetEditionHouseholdIdsAsync(editionId.Value, ct)
                : await lookup.GetWorkHouseholdIdsAsync(workId!.Value, ct);

            if (households.Count == 0)
            {
                // A book record on nobody's shelf (or none at all) is nobody's to read or change.
                await Deny(context, "You don't have access to this book.");
                return;
            }
        }
        else
        {
            // An /api/accounts/{accountId} route that the self check above already allowed.
            await next(context);
            return;
        }

        var required = HouseholdAccessRules.RequiredLevel(
            context.Request.Method, pattern, callerId.Value, routeAccountId);

        string? bestRole = null;
        foreach (var household in households)
        {
            var role = await lookup.GetRoleAsync(callerId.Value, household, ct);
            if (HouseholdAccessRules.Allows(role, required))
            {
                // A household route that also names a book record, like tagging a book, needs that
                // book on this household's shelf, or a member could reach another family's book.
                // Checked only after membership, so outsiders learn nothing about whose shelf holds what.
                if (householdId is not null && (workId is not null || editionId is not null))
                {
                    var holders = editionId is not null
                        ? await lookup.GetEditionHouseholdIdsAsync(editionId.Value, ct)
                        : await lookup.GetWorkHouseholdIdsAsync(workId!.Value, ct);
                    if (!holders.Contains(householdId.Value))
                    {
                        await Deny(context, "You don't have access to this book.");
                        return;
                    }
                }
                await next(context);
                return;
            }
            bestRole ??= role;
        }

        var message = bestRole is null
            ? "You don't have access to this household."
            : required == HouseholdAccessLevel.Owner
                ? "Only household owners can do this."
                : "ReadOnly members cannot modify data";
        await Deny(context, message);
    }

    private static Guid? ReadGuid(RouteValueDictionary values, string key)
        => values.TryGetValue(key, out var raw) && Guid.TryParse(raw?.ToString(), out var id) ? id : null;

    private static Task Deny(HttpContext context, string message)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return context.Response.WriteAsJsonAsync(new { error = message });
    }
}

public static class HouseholdAccessExtensions
{
    /// <summary>Registers the lookup the household access check uses.</summary>
    public static IServiceCollection AddHouseholdAccess(this IServiceCollection services)
        => services.AddScoped<IHouseholdAccessLookup, HouseholdAccessLookup>();

    /// <summary>Adds the household access check. Call after UseAuthentication and UseAuthorization.</summary>
    public static IApplicationBuilder UseHouseholdAccess(this IApplicationBuilder app)
        => app.UseMiddleware<HouseholdAccessMiddleware>();
}
