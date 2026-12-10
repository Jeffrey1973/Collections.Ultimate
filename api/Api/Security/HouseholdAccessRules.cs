namespace CollectionsUltimate.Api.Security;

/// <summary>The minimum household role a request needs.</summary>
public enum HouseholdAccessLevel
{
    /// <summary>Any member, ReadOnly included.</summary>
    Read,
    /// <summary>Owner or Member (not ReadOnly).</summary>
    Write,
    /// <summary>Owner only.</summary>
    Owner
}

/// <summary>
/// Decides which household role a request needs. Kept free of I/O so it can be unit tested.
/// </summary>
public static class HouseholdAccessRules
{
    public const string OwnerRole = "Owner";
    public const string ReadOnlyRole = "ReadOnly";

    /// <summary>
    /// Returns the access level a request needs, from its HTTP method and route pattern.
    /// </summary>
    /// <param name="method">HTTP method, e.g. GET.</param>
    /// <param name="routePattern">The endpoint's route pattern, e.g. /api/households/{householdId:guid}.</param>
    /// <param name="callerAccountId">The signed-in account.</param>
    /// <param name="routeAccountId">The {accountId} route value, when the route has one.</param>
    public static HouseholdAccessLevel RequiredLevel(
        string method,
        string routePattern,
        Guid callerAccountId,
        Guid? routeAccountId)
    {
        var pattern = Normalize(routePattern);
        var m = method.ToUpperInvariant();

        // Renaming or deleting a household, and managing who is in it, is for owners.
        if (pattern == "/api/households/{householdId}" && (m == "PUT" || m == "DELETE"))
            return HouseholdAccessLevel.Owner;

        if (pattern == "/api/households/{householdId}/members" && m == "POST")
            return HouseholdAccessLevel.Owner;

        if (pattern == "/api/households/{householdId}/members/{accountId}")
        {
            if (m == "PATCH")
                return HouseholdAccessLevel.Owner;
            if (m == "DELETE")
                // Any member may leave a household; removing someone else is for owners.
                return routeAccountId == callerAccountId
                    ? HouseholdAccessLevel.Read
                    : HouseholdAccessLevel.Owner;
        }

        // Invite links let someone join, so only owners create, list or cancel them.
        if (pattern.StartsWith("/api/households/{householdId}/invites", StringComparison.OrdinalIgnoreCase))
            return HouseholdAccessLevel.Owner;

        // Linking an account to a household as Owner must not let anyone claim a household.
        if (pattern == "/api/accounts/{accountId}/households/{householdId}" && m == "POST")
            return HouseholdAccessLevel.Owner;

        return m is "GET" or "HEAD" or "OPTIONS"
            ? HouseholdAccessLevel.Read
            : HouseholdAccessLevel.Write;
    }

    /// <summary>True when a member with <paramref name="role"/> meets <paramref name="required"/>.</summary>
    public static bool Allows(string? role, HouseholdAccessLevel required)
    {
        if (string.IsNullOrWhiteSpace(role))
            return false; // not a member

        return required switch
        {
            HouseholdAccessLevel.Read => true,
            HouseholdAccessLevel.Write => !string.Equals(role, ReadOnlyRole, StringComparison.OrdinalIgnoreCase),
            HouseholdAccessLevel.Owner => string.Equals(role, OwnerRole, StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    /// <summary>Drops route constraints, so "{householdId:guid}" becomes "{householdId}".</summary>
    public static string Normalize(string routePattern)
    {
        var sb = new System.Text.StringBuilder(routePattern.Length);
        var inParam = false;
        var skipping = false;
        foreach (var c in routePattern)
        {
            if (c == '{') { inParam = true; skipping = false; sb.Append(c); continue; }
            if (c == '}') { inParam = false; skipping = false; sb.Append(c); continue; }
            if (inParam && c == ':') { skipping = true; continue; }
            if (!skipping) sb.Append(c);
        }
        var result = sb.ToString();
        if (!result.StartsWith('/')) result = "/" + result;
        return result.TrimEnd('/');
    }
}
