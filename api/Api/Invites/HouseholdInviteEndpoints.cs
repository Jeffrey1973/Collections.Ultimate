using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Security.Claims;

namespace CollectionsUltimate.Api.Invites;

public sealed record CreateInviteRequest(string? Role);

public static class HouseholdInviteEndpoints
{
    /// <summary>How long a link works.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>Roles a link can give. Ownership is handed over in the members list, not by link.</summary>
    public static readonly string[] Roles = ["Member", "ReadOnly"];

    public static IServiceCollection AddHouseholdInvites(this IServiceCollection services)
    {
        services.AddScoped<IHouseholdInviteStore, HouseholdInviteStore>();
        services.TryAddSingleton(TimeProvider.System);
        return services;
    }

    /// <summary>
    /// Owners create, list and cancel links under /api/households/{householdId}/invites
    /// (HouseholdAccessRules makes these owner-only). Anyone signed in can look at and accept a
    /// link at /api/invites/{token}: holding the secret is the permission.
    /// </summary>
    public static IEndpointRouteBuilder MapHouseholdInvites(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/households/{householdId:guid}/invites", async (
            HttpContext http,
            Guid householdId,
            CreateInviteRequest? request,
            IHouseholdInviteStore store,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            var role = Roles.FirstOrDefault(r => string.Equals(r, request?.Role ?? "Member", StringComparison.OrdinalIgnoreCase));
            if (role is null)
                return Results.BadRequest(new { message = "Role must be Member or ReadOnly." });

            var accountId = await CallerAsync(http, store, ct);
            if (accountId is null) return Results.Unauthorized();

            var token = InviteToken.Create();
            var expires = clock.GetUtcNow() + Lifetime;
            var id = await store.CreateAsync(householdId, accountId.Value, role, InviteToken.Hash(token), expires, ct);

            // The only time the secret leaves the server: the owner copies the link from this answer.
            return Results.Ok(new { id, token, role, expiresUtc = expires });
        }).RequireAuthorization();

        app.MapGet("/api/households/{householdId:guid}/invites", async (
            Guid householdId,
            IHouseholdInviteStore store,
            TimeProvider clock,
            CancellationToken ct) =>
            Results.Ok(await store.ListPendingAsync(householdId, clock.GetUtcNow(), ct)))
            .RequireAuthorization();

        app.MapDelete("/api/households/{householdId:guid}/invites/{inviteId:guid}", async (
            Guid householdId,
            Guid inviteId,
            IHouseholdInviteStore store,
            CancellationToken ct) =>
            await store.CancelAsync(householdId, inviteId, ct) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization();

        app.MapGet("/api/invites/{token}", async (
            string token,
            IHouseholdInviteStore store,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            if (!InviteToken.LooksValid(token)) return Results.NotFound();
            var invite = await store.PreviewAsync(InviteToken.Hash(token), ct);
            if (invite is null) return Results.NotFound();

            var status = invite.Used ? "used" : invite.ExpiresUtc <= clock.GetUtcNow() ? "expired" : "open";
            return Results.Ok(new
            {
                householdName = invite.HouseholdName,
                role = invite.Role,
                invitedBy = invite.InvitedBy,
                expiresUtc = invite.ExpiresUtc,
                status,
            });
        }).RequireAuthorization();

        app.MapPost("/api/invites/{token}/accept", async (
            HttpContext http,
            string token,
            IHouseholdInviteStore store,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            if (!InviteToken.LooksValid(token)) return Results.NotFound(new { status = "notFound" });

            // The account is made by POST /api/auth/login when the person first signs in.
            var accountId = await CallerAsync(http, store, ct);
            if (accountId is null) return Results.Unauthorized();

            var result = await store.AcceptAsync(InviteToken.Hash(token), accountId.Value, clock.GetUtcNow(), ct);
            return result.Outcome switch
            {
                InviteAcceptOutcome.Joined => Results.Ok(new { status = "joined", householdId = result.HouseholdId, role = result.Role }),
                InviteAcceptOutcome.AlreadyMember => Results.Ok(new { status = "alreadyMember", householdId = result.HouseholdId }),
                InviteAcceptOutcome.Expired => Results.Json(new { status = "expired" }, statusCode: StatusCodes.Status410Gone),
                InviteAcceptOutcome.Used => Results.Json(new { status = "used" }, statusCode: StatusCodes.Status410Gone),
                _ => Results.NotFound(new { status = "notFound" }),
            };
        }).RequireAuthorization();

        return app;
    }

    private static async Task<Guid?> CallerAsync(HttpContext http, IHouseholdInviteStore store, CancellationToken ct)
    {
        var sub = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? http.User.FindFirstValue("sub");
        return string.IsNullOrEmpty(sub) ? null : await store.FindAccountIdAsync(sub, ct);
    }
}
