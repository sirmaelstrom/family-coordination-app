using FamilyCoordinationApp.Authorization;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.Dtos;
using FamilyCoordinationApp.Services.Interfaces;
using FamilyCoordinationApp.Tenancy;

namespace FamilyCoordinationApp.Endpoints;

/// <summary>
/// Minimal-API surface for Settings island B (Connections, strangler — mirrors <see cref="SettingsEndpoints"/>):
/// an <c>/api/settings/connections</c> group behind the /api login gate and <c>.DisableAntiforgery()</c>, every
/// handler taking the HouseholdId/UserId of the authenticated caller (M1, never client-supplied) as a
/// <see cref="CallerScope"/>. Thin over the existing <see cref="IHouseholdConnectionService"/> — the real
/// work is the island's client-side invite state machine, not this surface.
///
/// <para><b>200-with-outcome (review §8):</b> validate / accept return <c>200</c> with an outcome envelope
/// (<c>{ isValid, … }</c> / <c>{ success, … }</c>), NOT a 4xx — an invalid / expired / self / already-connected
/// code is an expected user-flow result, rendered inline as a warning today. This keeps the island's api.ts on
/// the happy path and the error-mapping client-side (parity <c>MapValidationError</c>).</para>
///
/// <para><b>Non-empty 4xx (review R-B4):</b> the only genuine 4xx here is <c>401</c> (unresolved caller). Any
/// 4xx we add later must carry a body so callers receive specific detail instead of the generic /api backfill —
/// see <see cref="SettingsEndpoints"/>.</para>
///
/// <para><b>Disconnect M1 + idempotency (review R-B2):</b> <c>DELETE /connected/{householdId}</c> →
/// <c>DisconnectHouseholdsAsync(callerHh, householdId)</c>. M1 holds because one arg is ALWAYS the server-resolved
/// caller household — a caller can only affect a pairing involving their own household (passing a stranger's id
/// just no-ops). The service no-ops to nothing when the pairing is already gone, so the endpoint stays a clean
/// idempotent <c>204</c> (double-click safe).</para>
/// </summary>
public static class SettingsConnectionsEndpoints
{
    public static IEndpointRouteBuilder MapSettingsConnectionsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/settings/connections")
            // Login: the /api gate (the FallbackPolicy in Program.cs), not a per-group RequireAuthorization().
            .RequireTenant()
            .DisableAntiforgery();

        group.MapGet("/", GetConnections);
        group.MapPost("/invite", GenerateInvite).RequireRateLimiting(RateLimitPolicies.Invite);
        group.MapDelete("/invite", CancelInvite);
        group.MapPost("/validate", ValidateCode).RequireRateLimiting(RateLimitPolicies.Invite);
        group.MapPost("/accept", AcceptCode).RequireRateLimiting(RateLimitPolicies.Invite);
        group.MapDelete("/connected/{householdId:int}", Disconnect);

        return app;
    }

    /// <summary>#1 GET / — the active invite (null when none) + connected households, in one payload (parity LoadData).</summary>
    private static async Task<IResult> GetConnections(
        CallerScope caller,
        IHouseholdConnectionService connectionService,
        CancellationToken ct)
    {
        var invite = await connectionService.GetActiveInviteAsync(caller.HouseholdId, ct);
        var connected = await connectionService.GetConnectedHouseholdsAsync(caller.HouseholdId, ct);

        return Results.Ok(new ConnectionsDto(
            invite is null ? null : new ConnectionInviteDto(invite.InviteCode, invite.ExpiresAt),
            connected.Select(c => new ConnectedFamilyDto(c.HouseholdId, c.HouseholdName, c.ConnectedAt)).ToList()));
    }

    /// <summary>#2 POST /invite — generate (replaces any existing active invite) → the new code (201).</summary>
    private static async Task<IResult> GenerateInvite(
        CallerScope caller,
        IHouseholdConnectionService connectionService,
        CancellationToken ct)
    {
        var invite = await connectionService.GenerateInviteAsync(caller.HouseholdId, caller.UserId, cancellationToken: ct);
        return Results.Created(
            "/api/settings/connections",
            new ConnectionInviteDto(invite.InviteCode, invite.ExpiresAt));
    }

    /// <summary>#3 DELETE /invite — cancel the household's active invite → 204 (idempotent; no active invite is a no-op).</summary>
    private static async Task<IResult> CancelInvite(
        CallerScope caller,
        IHouseholdConnectionService connectionService,
        CancellationToken ct)
    {
        await connectionService.InvalidateInviteAsync(caller.HouseholdId, ct);
        return Results.NoContent();
    }

    /// <summary>#4 POST /validate — check a code WITHOUT connecting → 200 outcome envelope (parity: warning, never an HTTP error).</summary>
    private static async Task<IResult> ValidateCode(
        ValidateRequest req,
        CallerScope caller,
        IHouseholdConnectionService connectionService,
        CancellationToken ct)
    {
        // An empty/whitespace code is treated as invalid (the island guards length===6, but stay on the 200
        // envelope and never let a null code reach the service's .Trim()).
        if (string.IsNullOrWhiteSpace(req.Code))
        {
            return Results.Ok(new ValidateInviteResultDto(false, null, HouseholdConnectionService.InvalidInviteError));
        }

        var (isValid, householdName, error) = await connectionService.ValidateInviteCodeAsync(req.Code, caller.HouseholdId, ct);
        return Results.Ok(new ValidateInviteResultDto(isValid, householdName, error));
    }

    /// <summary>#5 POST /accept — establish the connection → 200 outcome envelope (failure returns to the entry view, review R-B3).</summary>
    private static async Task<IResult> AcceptCode(
        AcceptRequest req,
        CallerScope caller,
        IHouseholdConnectionService connectionService,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Code))
        {
            return Results.Ok(new AcceptInviteResultDto(false, null, HouseholdConnectionService.InvalidInviteError));
        }

        var (success, connectedName, error) = await connectionService.AcceptInviteAsync(req.Code, caller.HouseholdId, caller.UserId, ct);
        return Results.Ok(new AcceptInviteResultDto(success, connectedName, error));
    }

    /// <summary>#6 DELETE /connected/{householdId} — stop sharing with a connected household → 204 (M1 + idempotent, review R-B2).</summary>
    private static async Task<IResult> Disconnect(
        int householdId,
        CallerScope caller,
        IHouseholdConnectionService connectionService,
        CancellationToken ct)
    {
        // M1: one arg is always the resolved caller household, so this can only drop a pairing involving the
        // caller. A stranger id (or an already-gone pairing) no-ops → still 204.
        await connectionService.DisconnectHouseholdsAsync(caller.HouseholdId, householdId, ct);
        return Results.NoContent();
    }
}

// ─── Request DTOs ───────────────────────────────────────────────────────────────

public sealed record ValidateRequest(string Code);
public sealed record AcceptRequest(string Code);
