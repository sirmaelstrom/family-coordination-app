using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using FamilyCoordinationApp.Authorization;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.AgentAccess;
using FamilyCoordinationApp.Services.Digest;
using FamilyCoordinationApp.Services.Dtos;
using FamilyCoordinationApp.Services.Interfaces;
using FamilyCoordinationApp.Tenancy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FamilyCoordinationApp.Endpoints;

/// <summary>
/// Minimal-API surface for chores + the board (WP-06). Mirrors <c>ShoppingListEndpoints</c>: a
/// <c>/api/chores</c> group behind the /api login gate and <c>.DisableAntiforgery()</c>, every handler
/// taking the HouseholdId/UserId of the authenticated caller (M1, never client-supplied) as the
/// <see cref="CallerScope"/> that <see cref="CallerTenantMiddleware"/> resolved. Writes delegate to <see cref="IChoreService"/>; the board read +
/// the per-mutation response projection delegate to <see cref="IChoreBoardService"/> (ONE projection — no
/// card/mutation-response drift, M9). The service's typed exceptions map to HTTP status at the /api exception
/// branch (<see cref="ApiExceptionResponse"/>, quest 940b4022), not here:
/// <see cref="ConcurrencyConflictException"/> → 409 (xmin conflict, M7/M12),
/// <see cref="ChoreValidationException"/> → 400 (illegal transition / bad input, MN8),
/// <see cref="HouseholdMembershipException"/> → 400 (a user id outside the household, or a disabled member newly assigned),
/// <see cref="ChoreNotFoundException"/> → 404 (also covers cross-household access, M1).
/// </summary>
public static class ChoresEndpoints
{
    public static IEndpointRouteBuilder MapChoresEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/chores")
            // Login: the /api gate (the FallbackPolicy in Program.cs), not a per-group RequireAuthorization().
            .RequireTenant()
            .DisableAntiforgery();

        group.MapGet("/board", GetBoard);

        group.MapPost("/", CreateChore);
        group.MapPut("/{choreId:int}", UpdateChore);
        group.MapDelete("/{choreId:int}", DeleteChore);

        group.MapPost("/{choreId:int}/claim", ClaimChore);
        group.MapPost("/{choreId:int}/take", TakeChore);
        group.MapPost("/{choreId:int}/drop", DropChore);
        group.MapPost("/{choreId:int}/handoff", HandOffChore);
        group.MapPost("/{choreId:int}/complete", CompleteChore);
        group.MapPatch("/{choreId:int}/snooze", SnoozeChore);
        group.MapPost("/{choreId:int}/keep", KeepChore);
        group.MapPost("/{choreId:int}/roster/assign", AssignRoster);
        group.MapPost("/{choreId:int}/roster/commit", CommitRoster);
        group.MapPost("/{choreId:int}/roster/leave", LeaveRoster);
        group.MapPost("/{choreId:int}/photo", UploadChorePhoto).RequireRateLimiting(RateLimitPolicies.Upload);

        // Phase-14 checklist (subtasks): versionless / last-write-wins — NO version field on any of these.
        group.MapPost("/{choreId:int}/subtasks", CreateSubtask);
        group.MapPut("/{choreId:int}/subtasks/reorder", ReorderSubtasks);
        group.MapPut("/{choreId:int}/subtasks/{subtaskId:int}", UpdateSubtask);
        group.MapDelete("/{choreId:int}/subtasks/{subtaskId:int}", DeleteSubtask);

        group.MapPatch("/me/default-view", SetDefaultView);
        group.MapPatch("/me/capacity", SetCapacity);

        // v1.1 (WP-06): equity distribution lens + digest settings + dev backfill — all cookie-authed,
        // household-scoped via CallerScope (M1).
        group.MapGet("/equity", GetEquity);
        // In-app weekly recap lens (digest content + week-over-week trend). Cookie-authed, household-scoped.
        group.MapGet("/recap", GetRecap);
        // Chore-history ledger (C): completion feed + weave scaffold + ghost rows + gone-quiet band. Read-only,
        // household-scoped. Its own cached payload, mirroring the /board /equity /recap lens idiom (D1).
        group.MapGet("/ledger", GetLedger);
        group.MapGet("/digest-settings", GetDigestSettings);
        group.MapPut("/digest-settings", UpdateDigestSettings);
        group.MapPost("/seed-starter", SeedStarter);

        // v1.1 (WP-06, E8/E9): the cron-triggered digest run endpoint. Mapped on the TOP-LEVEL app — NOT on
        // `group` — because `group` is tenant-scoped to a signed-in caller, which would break the shared-secret cron
        // design (council). AllowAnonymous opts it out of the /api login gate (the FallbackPolicy, quest 82fc7f54);
        // the shared-secret token via header is its only gate (MN10). Antiforgery disabled (no cookie/form).
        app.MapPost("/api/chores/digest/run", RunDigests).AllowAnonymous().DisableAntiforgery();

        return app;
    }

    // ─── Board ──────────────────────────────────────────────────────────────────

    private static async Task<IResult> GetBoard(
        CallerScope caller,
        IChoreBoardService boardService,
        CancellationToken ct)
    {
        var board = await boardService.GetBoardAsync(caller.HouseholdId, caller.UserId, null, ct);
        return Results.Ok(board);
    }

    // ─── Chore CRUD ───────────────────────────────────────────────────────────────

    /// <summary>The operation name the quick-add sheet's request ids are recorded under, distinct from the agent's tools.</summary>
    private const string UiCreateChoreOperation = "ui:create_chore";

    /// <summary>
    /// The chore a recorded create saved. A chore id alone does not name it: ids are max+1 within a household, so
    /// deleting the newest chore hands its id to the next one. The time it was created tells the two apart.
    /// </summary>
    private sealed record SavedChore(int ChoreId, long CreatedAtMicroseconds);

    private static async Task<IResult> CreateChore(
        CreateChoreRequest req,
        CallerScope caller,
        IChoreService svc,
        IChoreBoardService boardService,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        IHouseholdClock clock,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        HttpContext http,
        CancellationToken ct)
    {
        if (!ImagePathPolicy.TryNormalize(req.PhotoPath, caller.HouseholdId, out var photoPath))
        {
            return Results.BadRequest(new { message = "Photo path is not valid." });
        }
        req = req with { PhotoPath = photoPath };
        var cmd = req.ToCommand();

        // A ChoreValidationException or HouseholdMembershipException (400) / ChoreNotFoundException (404) /
        // ConcurrencyConflictException (409) from any chore service call is answered by the /api exception branch.
        if (req.RequestId is null)
        {
            var chore = await CreateAsync(ct);
            return Results.Created($"/api/chores/{chore.ChoreId}", await Project(boardService, chore, timeProvider, timeZone, dbFactory, caller.HouseholdId, ct));
        }

        // The day rule runs inside the recorded write, after the runner has looked for this submission under its lock:
        // a retry of a chore first due tomorrow, saved just before midnight, is answered with it after midnight too.
        Chore? createdChore = null;
        var runner = http.RequestServices.GetRequiredService<AgentCommandRunner>();
        var outcome = await runner.RunUiAddAsync(UiCreateChoreOperation, req.RequestId, cmd,
            async token =>
            {
                createdChore = await CreateAsync(token);
                return new SavedChore(createdChore.ChoreId, UiAddOnce.Microseconds(createdChore.CreatedAt));
            }, ct);

        if (outcome.Replayed) return Results.Ok(await ProjectSavedAsync(outcome.Result));
        return Results.Created($"/api/chores/{createdChore!.ChoreId}", await Project(boardService, createdChore, timeProvider, timeZone, dbFactory, caller.HouseholdId, ct));

        // A "first due" floor (Chore.SnoozedUntil) must be in the future — same rule as the quick-snooze
        // endpoint (ResolveSnooze). Resolve today in the household tz (MN4 — never client date math).
        Task<Chore> CreateAsync(CancellationToken token)
        {
            var (floorOk, floorError) = ValidateFloor(req.SnoozedUntil, clock.Today(caller.HouseholdId));
            if (!floorOk) throw new ChoreValidationException(floorError!);
            return svc.CreateChoreAsync(caller.HouseholdId, caller.UserId, cmd, token);
        }

        // Answer with the chore as it is now: someone may have done, edited or deleted it since.
        async Task<ChoreDto> ProjectSavedAsync(SavedChore saved)
        {
            await using var current = await dbFactory.CreateDbContextAsync(ct);
            var now = await current.Chores
                .Include(c => c.Subtasks)
                .FirstOrDefaultAsync(c => c.ChoreId == saved.ChoreId, ct);
            if (now is null || UiAddOnce.Microseconds(now.CreatedAt) != saved.CreatedAtMicroseconds)
            {
                throw new ConflictException(
                    "That chore was already added, and has since been deleted. It was not added again.");
            }
            // A one-off chore someone has done is off the board: answering with it would say "added" for nothing shown.
            if (now.Status != ChoreStatus.Active)
            {
                throw new ConflictException(
                    "That chore was already added, and has since been done. It was not added again.");
            }
            return await Project(boardService, now, timeProvider, timeZone, dbFactory, caller.HouseholdId, ct);
        }
    }

    private static async Task<IResult> UpdateChore(
        int choreId,
        UpdateChoreRequest req,
        CallerScope caller,
        IChoreService svc,
        IChoreBoardService boardService,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        IHouseholdClock clock,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        // A "next due" floor (Chore.SnoozedUntil) must be in the future — same rule as the quick-snooze
        // endpoint (ResolveSnooze). Resolve today in the household tz (MN4 — never client date math).
        var today = clock.Today(caller.HouseholdId);
        var (floorOk, floorError) = ValidateFloor(req.SnoozedUntil, today);
        if (!floorOk && !await IsStoredFloorAsync(dbFactory, choreId, req.SnoozedUntil, ct))
        {
            return Results.BadRequest(new { message = floorError });
        }

        if (!ImagePathPolicy.TryNormalize(req.PhotoPath, caller.HouseholdId, out var photoPath))
        {
            return Results.BadRequest(new { message = "Photo path is not valid." });
        }
        req = req with { PhotoPath = photoPath };

        var chore = await svc.UpdateChoreAsync(caller.HouseholdId, choreId, req.ToCommand(), req.Version, ct, caller.UserId);
        return Results.Ok(await Project(boardService, chore, timeProvider, timeZone, dbFactory, caller.HouseholdId, ct));
    }

    /// <summary>
    /// Whether <paramref name="floor"/> is the date already stored on the chore. A snooze that has run out still
    /// marks the turn it skipped, so an edit that leaves it alone sends it back and must not be refused.
    /// </summary>
    private static async Task<bool> IsStoredFloorAsync(
        IDbContextFactory<ApplicationDbContext> dbFactory, int choreId, DateOnly? floor, CancellationToken ct)
    {
        await using var context = await dbFactory.CreateDbContextAsync(ct);
        return await context.Chores.AnyAsync(c => c.ChoreId == choreId && c.SnoozedUntil == floor, ct);
    }

    private static async Task<IResult> DeleteChore(
        int choreId,
        [FromBody] VersionRequest req,
        CallerScope caller,
        IChoreService svc,
        CancellationToken ct)
    {
        await svc.DeleteChoreAsync(caller.HouseholdId, choreId, req.Version, ct);
        return Results.NoContent();
    }

    // ─── Claim state machine ──────────────────────────────────────────────────────

    private static async Task<IResult> ClaimChore(
        int choreId,
        VersionRequest req,
        CallerScope caller,
        IChoreService svc,
        IChoreBoardService boardService,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        var chore = await svc.ClaimAsync(caller.HouseholdId, choreId, caller.UserId, req.Version, ct);
        return Results.Ok(await Project(boardService, chore, timeProvider, timeZone, dbFactory, caller.HouseholdId, ct));
    }

    private static async Task<IResult> TakeChore(
        int choreId,
        VersionRequest req,
        CallerScope caller,
        IChoreService svc,
        IChoreBoardService boardService,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        var chore = await svc.TakeAsync(caller.HouseholdId, choreId, caller.UserId, req.Version, ct);
        return Results.Ok(await Project(boardService, chore, timeProvider, timeZone, dbFactory, caller.HouseholdId, ct));
    }

    private static async Task<IResult> DropChore(
        int choreId,
        VersionRequest req,
        CallerScope caller,
        IChoreService svc,
        IChoreBoardService boardService,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        var chore = await svc.DropAsync(caller.HouseholdId, choreId, caller.UserId, req.Version, ct);
        return Results.Ok(await Project(boardService, chore, timeProvider, timeZone, dbFactory, caller.HouseholdId, ct));
    }

    private static async Task<IResult> HandOffChore(
        int choreId,
        HandOffRequest req,
        CallerScope caller,
        IChoreService svc,
        IChoreBoardService boardService,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        var chore = await svc.HandOffAsync(caller.HouseholdId, choreId, caller.UserId, req.TargetUserId, req.Version, ct);
        return Results.Ok(await Project(boardService, chore, timeProvider, timeZone, dbFactory, caller.HouseholdId, ct));
    }

    private static async Task<IResult> CompleteChore(
        int choreId,
        CompleteRequest req,
        CallerScope caller,
        IChoreService svc,
        IChoreBoardService boardService,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        if (!ImagePathPolicy.TryNormalize(req.PhotoPath, caller.HouseholdId, out var photoPath))
        {
            return Results.BadRequest(new { message = "Photo path is not valid." });
        }

        var chore = await svc.CompleteAsync(
            caller.HouseholdId, choreId, caller.UserId, req.Note, photoPath, req.ParticipantUserIds, req.Version, ct);
        return Results.Ok(await Project(boardService, chore, timeProvider, timeZone, dbFactory, caller.HouseholdId, ct));
    }

    // ─── Snooze / set-next-due (the board quick-snooze path) ────────────────────────

    /// <summary>
    /// PATCH /api/chores/{id}/snooze — set or clear the chore's next-due floor (M1, household-scoped). The body
    /// carries EXACTLY one of <c>days</c> / <c>until</c> (or NEITHER, to un-snooze) plus the xmin
    /// <c>version</c>. The floor date is resolved SERVER-side in the household timezone via
    /// <see cref="ResolveSnooze"/> (MN4 — never client date math). Invalid input → 400 with a non-empty body
    /// (a specific message beats the generic /api backfill — never <c>Results.BadRequest()</c>).
    /// </summary>
    private static async Task<IResult> SnoozeChore(
        int choreId,
        SnoozeRequest req,
        CallerScope caller,
        IChoreService svc,
        IChoreBoardService boardService,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        IHouseholdClock clock,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        var today = clock.Today(caller.HouseholdId);

        var (ok, until, error) = ResolveSnooze(req.Days, req.Until, today);
        if (!ok)
        {
            return Results.BadRequest(new { message = error });
        }

        var chore = await svc.SnoozeAsync(caller.HouseholdId, choreId, caller.UserId, until, req.Version, ct);
        return Results.Ok(await Project(boardService, chore, timeProvider, timeZone, dbFactory, caller.HouseholdId, ct));
    }

    private static async Task<IResult> KeepChore(
        int choreId,
        VersionRequest req,
        CallerScope caller,
        IChoreService svc,
        IChoreBoardService boardService,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        var chore = await svc.KeepAsync(caller.HouseholdId, choreId, caller.UserId, req.Version, ct);
        return Results.Ok(await Project(boardService, chore, timeProvider, timeZone, dbFactory, caller.HouseholdId, ct));
    }

    /// <summary>
    /// Resolve a snooze request into the floor date to persist, server-side against the tz-resolved
    /// <paramref name="today"/> (MN4 — never client relative-date math). Three VALID cases, in order:
    /// (1) <paramref name="days"/> set AND <paramref name="until"/> null ⇒ <c>today + days</c> (requires
    /// <c>days ≥ 1</c>); (2) <paramref name="until"/> set (and days null) ⇒ that date (requires
    /// <c>until &gt; today</c>); (3) BOTH null ⇒ clear / un-snooze (NOT an error). Rejected (→ non-empty
    /// message): days AND a non-null until together (ambiguous); <c>days &lt; 1</c>; a resolved/explicit
    /// <c>until ≤ today</c>. Extracted <c>internal static</c> so it is unit-testable without a
    /// WebApplicationFactory (P3).
    /// </summary>
    internal static (bool Ok, DateOnly? Until, string? Error) ResolveSnooze(int? days, DateOnly? until, DateOnly today)
    {
        if (days is not null && until is not null)
        {
            return (false, null, "Provide either a number of days or a date, not both.");
        }

        if (days is { } d)
        {
            return d < 1
                ? (false, null, "Snooze days must be at least 1.")
                : (true, today.AddDays(d), null);
        }

        if (until is { } u)
        {
            return u <= today
                ? (false, null, "The next-due date must be in the future.")
                : (true, u, null);
        }

        // Neither supplied ⇒ clear the floor (un-snooze).
        return (true, null, null);
    }

    /// <summary>
    /// Validate a next-due FLOOR supplied through the create ("first due") / edit ("next due") write paths
    /// (<see cref="Chore.SnoozedUntil"/>) against the tz-resolved <paramref name="today"/>. A floor must be in
    /// the FUTURE (<c>today &lt; floor</c>) — the SAME rule <see cref="ResolveSnooze"/> enforces for the
    /// quick-snooze endpoint, so the two write paths cannot diverge: previously create/update persisted the
    /// floor unvalidated, so a non-future date the PATCH path rejects could still be saved here — inert
    /// (<c>IsSnoozed</c> computes false ⇒ no chip) yet, for a Fixed chore, enough to silently skip a slot
    /// (the skip rule keys on <c>SnoozedUntil &gt; slot</c>, not on the snooze being active). <c>null</c> ⇒ ok
    /// (no floor / cleared). Extracted <c>internal static</c> so it is unit-testable without a
    /// WebApplicationFactory (mirrors <see cref="ResolveSnooze"/>, P3). An edit may
    /// send back the floor already stored, even when it has passed (<see cref="IsStoredFloorAsync"/>), so this
    /// rejects only a genuinely new non-future value.
    /// </summary>
    internal static (bool Ok, string? Error) ValidateFloor(DateOnly? floor, DateOnly today)
        => floor is { } f && f <= today
            ? (false, "The next-due date must be in the future.")
            : (true, null);

    // ─── Roster (multi-person named soft roster, rework) ────────────────────────────

    private static async Task<IResult> AssignRoster(
        int choreId,
        AssignRosterRequest req,
        CallerScope caller,
        IChoreService svc,
        IChoreBoardService boardService,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        var chore = await svc.AssignToRosterAsync(caller.HouseholdId, choreId, caller.UserId, req.SubjectUserId, req.Version, ct);
        return Results.Ok(await Project(boardService, chore, timeProvider, timeZone, dbFactory, caller.HouseholdId, ct));
    }

    private static async Task<IResult> CommitRoster(
        int choreId,
        VersionRequest req,
        CallerScope caller,
        IChoreService svc,
        IChoreBoardService boardService,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        var chore = await svc.CommitToRosterAsync(caller.HouseholdId, choreId, caller.UserId, req.Version, ct);
        return Results.Ok(await Project(boardService, chore, timeProvider, timeZone, dbFactory, caller.HouseholdId, ct));
    }

    private static async Task<IResult> LeaveRoster(
        int choreId,
        LeaveRosterRequest req,
        CallerScope caller,
        IChoreService svc,
        IChoreBoardService boardService,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        var chore = await svc.LeaveRosterAsync(caller.HouseholdId, choreId, caller.UserId, req.SubjectUserId, req.Version, ct);
        return Results.Ok(await Project(boardService, chore, timeProvider, timeZone, dbFactory, caller.HouseholdId, ct));
    }

    // ─── Photo upload (dedicated multipart route, council C2) ───────────────────────

    private static async Task<IResult> UploadChorePhoto(
        int choreId,
        [FromForm] IFormFile file,
        CallerScope caller,
        IImageService imageService,
        CancellationToken ct)
    {
        if (file is null || file.Length == 0) return Results.BadRequest(new { message = "File is required" });

        // Size / extension / content-type refusals are DomainValidationException → 400 at the /api branch.
        var path = await imageService.SaveImageAsync(file, caller.HouseholdId, ct);
        return Results.Ok(new { photoPath = path });
    }

    // ─── Checklist / subtasks (Phase 14 — versionless, last-write-wins) ─────────────

    private static async Task<IResult> CreateSubtask(
        int choreId,
        CreateSubtaskRequest req,
        CallerScope caller,
        IChoreSubtaskService svc,
        CancellationToken ct)
    {
        var dto = await svc.CreateAsync(caller.HouseholdId, choreId, req.Title, ct);
        return Results.Ok(dto);
    }

    private static async Task<IResult> UpdateSubtask(
        int choreId,
        int subtaskId,
        UpdateSubtaskRequest req,
        CallerScope caller,
        IChoreSubtaskService svc,
        CancellationToken ct)
    {
        // caller.UserId is the "who ticked it" actor captured when this flips the item to done (M1).
        var dto = await svc.UpdateAsync(caller.HouseholdId, choreId, subtaskId, caller.UserId, req.Title, req.IsDone, req.SortOrder, ct);
        return Results.Ok(dto);
    }

    private static async Task<IResult> ReorderSubtasks(
        int choreId,
        ReorderSubtasksRequest req,
        CallerScope caller,
        IChoreSubtaskService svc,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        // The chore must exist in the household (else 404). Mirrors the subtask CRUD scoping (M1).
        bool choreExists;
        await using (var context = await dbFactory.CreateDbContextAsync(ct))
        {
            choreExists = await context.Chores
                .AnyAsync(c => c.ChoreId == choreId, ct);
        }
        if (!choreExists) return Results.NotFound();

        await svc.ReorderAsync(caller.HouseholdId, choreId, req.OrderedSubtaskIds ?? new List<int>(), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteSubtask(
        int choreId,
        int subtaskId,
        CallerScope caller,
        IChoreSubtaskService svc,
        CancellationToken ct)
    {
        await svc.DeleteAsync(caller.HouseholdId, choreId, subtaskId, ct);
        return Results.NoContent();
    }

    // ─── Per-user default lens (D18, council M7 pinned route) ───────────────────────

    private static async Task<IResult> SetDefaultView(
        DefaultViewRequest req,
        CallerScope caller,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        var (outcome, normalized) = await ApplyDefaultViewAsync(dbFactory, caller.HouseholdId, caller.UserId, req.View, ct);
        return outcome switch
        {
            DefaultViewOutcome.Ok => Results.Ok(new { view = normalized }),
            DefaultViewOutcome.InvalidLens => Results.BadRequest(
                new { message = $"Unknown lens id '{req.View}'. Valid: {string.Join(", ", ChoreLens.All)}" }),
            _ => Results.Unauthorized()
        };
    }

    internal enum DefaultViewOutcome { Ok, InvalidLens, UserMissing }

    /// <summary>
    /// Core of <see cref="SetDefaultView"/>, extracted so it is unit-testable without a WebApplicationFactory
    /// (council M10). null/blank clears the preference to the default (Needs-attention); a non-null value MUST
    /// be a canonical lens id (council M6 — anything else is rejected, never coerced, MN8); the write is scoped
    /// to <paramref name="userId"/> WITHIN <paramref name="householdId"/> (the resolved caller, M1). Both come
    /// from the resolver, never from client input. The "Tenant" query filter scopes the user lookup to the
    /// caller's household, so another household's user id finds nothing (WP-05 removed the household predicate).
    /// </summary>
    internal static async Task<(DefaultViewOutcome Outcome, string? Normalized)> ApplyDefaultViewAsync(
        IDbContextFactory<ApplicationDbContext> dbFactory,
        int householdId,
        int userId,
        string? requestedView,
        CancellationToken ct)
    {
        string? view = string.IsNullOrWhiteSpace(requestedView) ? null : requestedView.Trim();
        if (view is not null && !ChoreLens.All.Contains(view))
        {
            return (DefaultViewOutcome.InvalidLens, null);
        }

        await using var context = await dbFactory.CreateDbContextAsync(ct);
        var entity = await context.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (entity is null) return (DefaultViewOutcome.UserMissing, null);

        entity.ChoresDefaultView = view;
        await context.SaveChangesAsync(ct);

        return (DefaultViewOutcome.Ok, view);
    }

    // ─── Per-user physical-capacity tier (Phase 15 WP-04, D2/MN5) ────────────────────

    private static async Task<IResult> SetCapacity(
        CapacityRequest req,
        CallerScope caller,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        var (outcome, normalized) = await ApplyCapacityAsync(dbFactory, caller.HouseholdId, caller.UserId, req.Tier, ct);
        return outcome switch
        {
            CapacityOutcome.Ok => Results.Ok(new { tier = normalized }),
            CapacityOutcome.InvalidTier => Results.BadRequest(new { message = "Invalid capacity tier." }),
            _ => Results.Unauthorized()
        };
    }

    internal enum CapacityOutcome { Ok, InvalidTier, UserMissing }

    /// <summary>
    /// Core of <see cref="SetCapacity"/>, extracted so it is unit-testable without a WebApplicationFactory
    /// (mirrors <see cref="ApplyDefaultViewAsync"/>). A non-null tier MUST be a canonical
    /// <see cref="CapacityTier"/> value — anything else is rejected, never coerced (D2). <c>null</c> is the
    /// pre-migration default (treated as Full) and there is no client clear-to-null path. The write is scoped
    /// to <paramref name="userId"/> WITHIN <paramref name="householdId"/> (the resolved caller, MN5) — both come
    /// from the resolver, never from client input. The "Tenant" query filter scopes the user lookup to the
    /// caller's household, so another household's user id finds nothing (WP-05 removed the household predicate).
    /// </summary>
    internal static async Task<(CapacityOutcome Outcome, string? Normalized)> ApplyCapacityAsync(
        IDbContextFactory<ApplicationDbContext> dbFactory,
        int householdId,
        int userId,
        string? requestedTier,
        CancellationToken ct)
    {
        string? tier = string.IsNullOrWhiteSpace(requestedTier) ? null : requestedTier.Trim();
        if (tier is not null && !CapacityTier.All.Contains(tier))
        {
            return (CapacityOutcome.InvalidTier, null);
        }

        await using var context = await dbFactory.CreateDbContextAsync(ct);
        var entity = await context.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (entity is null) return (CapacityOutcome.UserMissing, null);

        entity.PhysicalCapacityTier = tier;
        await context.SaveChangesAsync(ct);

        return (CapacityOutcome.Ok, tier);
    }

    // ─── Equity distribution lens (v1.1 WP-06) ──────────────────────────────────────

    /// <summary>
    /// GET /api/chores/equity?window=week|all — the household equity distribution (M1, household-scoped).
    /// Mirrors <see cref="ChoreBoardService"/>'s member/chore fetch; the per-member distribution comes from
    /// <see cref="ChoreEquityCalculator"/> (effort-weighted, Monday-start week), while fallingBehind/up-for-grabs
    /// counts are computed over active chores via <see cref="ChoreStatusCalculator"/> + the SHARED
    /// <see cref="ChoreAttention"/> predicates — the same predicates the digest uses, so the lens and the
    /// digest never diverge (council MAJOR). Unknown <c>window</c> → 400.
    /// </summary>
    private static async Task<IResult> GetEquity(
        [FromQuery] string? window,
        CallerScope caller,
        ChoreEquityCalculator equityCalculator,
        ChorePlanningCalculator planningCalculator,
        ChoreStatusCalculator statusCalculator,
        TimeProvider timeProvider,
        TimeZoneInfo timeZone,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        if (!TryParseEquityWindow(window, out var equityWindow))
        {
            return Results.BadRequest(new { message = $"Unknown window '{window}'. Valid: week, all" });
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;

        await using var context = await dbFactory.CreateDbContextAsync(ct);

        var members = await context.Users
            .OrderBy(u => u.DisplayName)
            .Select(u => new MemberDto(u.Id, u.DisplayName, u.Initials, u.PictureUrl))
            .ToListAsync(ct);

        var completions = await context.ChoreCompletions
            .ToListAsync(ct);

        // Active chores only (mirror ChoreBoardService) for the attention counts.
        var activeChores = await context.Chores
            .Where(c => c.Status == ChoreStatus.Active)
            .ToListAsync(ct);

        // Planning footprint (Phase 15): ALL-TIME, household-scoped authorship across five lanes — these are
        // independent of the equity `window` (which governs only the physical lane). All HouseholdId-scoped (M1).
        var allChores = await context.Chores
            .ToListAsync(ct);

        var recipes = await context.Recipes
            .Where(r => !r.IsDeleted && r.CreatedByUserId != null)
            .ToListAsync(ct);

        var manualListItems = await context.ShoppingListItems
            .Where(s => s.IsManuallyAdded && s.AddedByUserId != null)
            .ToListAsync(ct);

        var choreEvents = await context.ChoreEvents
            .ToListAsync(ct);

        var mealEntries = await context.MealPlanEntries
            .Where(m => m.CreatedByUserId != null)
            .ToListAsync(ct);

        // Per-member physical-capacity tiers (Phase 15 WP-05, D3). A lightweight household-scoped projection
        // separate from the MemberDto projection (so the board DTO / ChoreDtos.cs stay untouched — MN1) and
        // filtered to the caller's household (no cross-tenant leakage — M1). null tier ⇒ Full.
        var tiersByUserId = (await context.Users
                .Select(u => new { u.Id, u.PhysicalCapacityTier })
                .ToListAsync(ct))
            .ToDictionary(u => u.Id, u => u.PhysicalCapacityTier);

        var equity = equityCalculator.Compute(completions, members, equityWindow, now, timeZone, tiersByUserId);

        var planning = planningCalculator.Compute(members, allChores, recipes, manualListItems, choreEvents, mealEntries);

        var fallingBehindCount = 0;
        var upForGrabsCount = 0;
        foreach (var chore in activeChores)
        {
            var dueness = statusCalculator.Compute(ChoreRecurrenceSnapshot.FromChore(chore), now, timeZone);

            // A snoozed chore is suppressed from BOTH attention counts (WP-04). It already reads Scheduled (so
            // falling-behind is moot), and this also drops it from up-for-grabs even when unclaimed.
            if (dueness.IsSnoozed)
            {
                continue;
            }

            if (ChoreAttention.IsFallingBehind(dueness.DueState))
            {
                fallingBehindCount++;
            }

            var isClaimStale = statusCalculator.IsClaimStale(chore.AssignmentKind, chore.ClaimedAt, now);
            if (ChoreAttention.IsUpForGrabs(chore.AssignmentKind, isClaimStale))
            {
                upForGrabsCount++;
            }
        }

        var dto = new ChoreEquityDto(
            Window: equityWindow == EquityWindow.Week ? "week" : "all",
            TotalPoints: equity.TotalPoints,
            TotalCompletions: equity.TotalCompletions,
            EqualSharePct: equity.EqualSharePct,
            FallingBehindCount: fallingBehindCount,
            UpForGrabsCount: upForGrabsCount,
            Members: equity.Members
                .Select(m => new MemberShareDto(
                    m.UserId, m.DisplayName, m.Initials, m.PictureUrl, m.Points, m.Completions, m.SharePct)
                {
                    // ExpectedSharePct is an init property, not a ctor param (Phase 15 WP-05).
                    ExpectedSharePct = m.ExpectedSharePct,
                })
                .ToList())
        {
            // Planning is ALL-TIME — independent of the window param (D5).
            Planning = planning,
            // The caller's own capacity tier rides the payload (P4); null ⇒ Full.
            CallerCapacityTier = tiersByUserId.GetValueOrDefault(caller.UserId),
        };

        return Results.Ok(dto);
    }

    /// <summary>
    /// Equity window allowlist (M16). Default <c>week</c> when null/blank; case-insensitive
    /// <c>week</c>/<c>all</c>; anything else is rejected (→ 400). Extracted <c>internal static</c> so the
    /// allowlist is unit-testable without a WebApplicationFactory.
    /// </summary>
    internal static bool TryParseEquityWindow(string? window, out EquityWindow parsed)
    {
        if (string.IsNullOrWhiteSpace(window))
        {
            parsed = EquityWindow.Week;
            return true;
        }

        switch (window.Trim().ToLowerInvariant())
        {
            case "week":
                parsed = EquityWindow.Week;
                return true;
            case "all":
                parsed = EquityWindow.All;
                return true;
            default:
                parsed = EquityWindow.Week;
                return false;
        }
    }

    // ─── Weekly recap lens (in-app digest view + week-over-week trend) ────────────────

    /// <summary>
    /// GET /api/chores/recap?weeks=N — the in-app weekly recap (M1, household-scoped). Returns the SAME
    /// current-week content the Discord digest posts (reusing <see cref="ChoreRecapService"/> over the shared
    /// <c>DigestBuilder</c>/equity/status pieces) plus a week-over-week completion/point trend. Read-only — it
    /// never sends to Discord or touches a webhook. <c>weeks</c> defaults to 8 and is clamped 1–26 by the service.
    /// </summary>
    private static async Task<IResult> GetRecap(
        [FromQuery] int? weeks,
        CallerScope caller,
        IChoreRecapService recapService,
        CancellationToken ct)
    {
        // HouseholdId comes from the resolved caller, never the client (M1). weeks is clamped in the service.
        var dto = await recapService.GetRecapAsync(caller.HouseholdId, weeks ?? 8, now: null, ct);
        return Results.Ok(dto);
    }

    // ─── Chore-history ledger lens (C — the browsable completion ledger) ──────────────────────────────

    /// <summary>
    /// GET /api/chores/ledger?weeks=N — the ledger read-model (M1, household-scoped): the completion feed, the
    /// weave scaffold, ghost rows (expected-but-missing beats, snoozed/slipped), and the gone-quiet band. Read
    /// only. <c>weeks</c> defaults to 12 (the weave is a 12×7 grid) and is clamped 1–26 by the service.
    /// </summary>
    private static async Task<IResult> GetLedger(
        [FromQuery] int? weeks,
        CallerScope caller,
        IChoreHistoryService historyService,
        CancellationToken ct)
    {
        // HouseholdId comes from the resolved caller, never the client (M1). weeks is clamped in the service.
        var result = await historyService.GetHistoryAsync(caller.HouseholdId, weeks ?? 12, now: null, ct);
        return Results.Ok(ChoreLedgerProjection.ToLedger(result));
    }

    // ─── Digest settings (v1.1 WP-06) ────────────────────────────────────────────────

    /// <summary>
    /// GET /api/chores/digest-settings — the safe, household-scoped settings view (never the webhook URL, MN7).
    /// Enums serialize camelCase (cadence:"weekly", sendDayOfWeek:"sunday"…).
    /// </summary>
    private static async Task<IResult> GetDigestSettings(
        CallerScope caller,
        IDigestSettingsService settingsService,
        CancellationToken ct)
    {
        var view = await settingsService.GetAsync(caller.HouseholdId, ct);
        return Results.Ok(view);
    }

    /// <summary>
    /// PUT /api/chores/digest-settings — upsert the household's settings (household-scoped, M1).
    /// The webhook field is TRI-STATE on the wire (see <see cref="DigestSettingsRequest"/>): omitted ⇒ leave
    /// unchanged, non-blank ⇒ set/encrypt, explicit null/"" ⇒ clear. Validation → 400.
    /// </summary>
    private static async Task<IResult> UpdateDigestSettings(
        [FromBody] DigestSettingsRequest req,
        CallerScope caller,
        IDigestSettingsService settingsService,
        CancellationToken ct)
    {
        // DigestSettingsValidationException → 400 at the /api exception branch.
        await settingsService.UpdateAsync(caller.HouseholdId, req.ToUpdate(), ct);
        var view = await settingsService.GetAsync(caller.HouseholdId, ct);
        return Results.Ok(view);
    }

    // ─── Dev backfill (v1.1 WP-06, E15) ──────────────────────────────────────────────

    /// <summary>
    /// POST /api/chores/seed-starter — seed the caller's household with the starter rooms+chores set
    /// (household-scoped, M1). <see cref="SeedData.SeedChoresAndRoomsAsync"/> is internally idempotent and
    /// returns void, so this probes first to report whether anything was actually seeded.
    /// </summary>
    private static async Task<IResult> SeedStarter(
        CallerScope caller,
        IDbContextFactory<ApplicationDbContext> dbFactory,
        CancellationToken ct)
    {
        bool alreadyHad;
        await using (var context = await dbFactory.CreateDbContextAsync(ct))
        {
            alreadyHad = await context.Rooms.AnyAsync(ct)
                || await context.Chores.AnyAsync(ct);
        }

        var seeded = !alreadyHad;
        await SeedData.SeedChoresAndRoomsAsync(dbFactory, caller.HouseholdId);

        return Results.Ok(new { seeded });
    }

    // ─── Digest run trigger (v1.1 WP-06, E8/E9 — NO cookie auth; shared-secret token) ─

    /// <summary>
    /// POST /api/chores/digest/run — the cron-triggered digest run. NOT cookie-authed (it's mapped on the
    /// top-level app, not the auth group). Gated by a shared-secret token supplied ONLY via the
    /// <c>X-Digest-Trigger-Token</c> header (MN10 — query-string tokens rejected), fixed-time compared.
    /// Unconfigured → 503; missing/mismatched token → 401. Both error bodies are NON-EMPTY JSON so callers get
    /// specific details instead of the generic /api backfill (v1.0 WP-08). On success →
    /// <see cref="IDigestService.RunDueAsync"/> → 200 { sent, skipped, failed }.
    /// </summary>
    private static async Task<IResult> RunDigests(
        HttpContext httpContext,
        IConfiguration configuration,
        IDigestService digestService,
        CancellationToken ct)
    {
        var configuredToken = configuration["CHORES_DIGEST_TRIGGER_TOKEN"];
        var presentedToken = httpContext.Request.Headers["X-Digest-Trigger-Token"].ToString();

        if (!ValidateTriggerToken(configuredToken, presentedToken))
        {
            // Distinguish "feature off" (503) from "bad/missing token" (401), both with non-empty bodies.
            return string.IsNullOrEmpty(configuredToken)
                ? Results.Json(new { error = "digest trigger disabled" }, statusCode: 503)
                : Results.Json(new { error = "unauthorized" }, statusCode: 401);
        }

        var summary = await digestService.RunDueAsync(null, ct);
        return Results.Ok(new
        {
            sent = summary.Sent,
            skipped = summary.Skipped,
            failed = summary.Failed
        });
    }

    /// <summary>
    /// Shared-secret token check for the digest run endpoint (M9). Extracted <c>internal static</c> so it is
    /// unit-testable without a WebApplicationFactory. Refuses when the token is unconfigured (refuse-if-
    /// unconfigured); otherwise requires a non-empty presented token equal to the configured one under a
    /// constant-time (<see cref="CryptographicOperations.FixedTimeEquals"/>) comparison over UTF-8 bytes.
    /// The caller is responsible for only ever sourcing <paramref name="presentedToken"/> from the request
    /// header, never the query string (MN10).
    /// </summary>
    internal static bool ValidateTriggerToken(string? configuredToken, string? presentedToken)
    {
        if (string.IsNullOrEmpty(configuredToken)) return false;
        if (string.IsNullOrEmpty(presentedToken)) return false;

        var configuredBytes = Encoding.UTF8.GetBytes(configuredToken);
        var presentedBytes = Encoding.UTF8.GetBytes(presentedToken);
        return CryptographicOperations.FixedTimeEquals(configuredBytes, presentedBytes);
    }

    // ─── Helpers ──────────────────────────────────────────────────────────────────

    private static async Task<ChoreDto> Project(
        IChoreBoardService boardService, Chore chore, TimeProvider timeProvider, TimeZoneInfo timeZone,
        IDbContextFactory<ApplicationDbContext> dbFactory, int householdId, CancellationToken ct)
    {
        // Phase 13: load the chore's PERSISTED room memberships (post dedup/normalize/validate) so a mutation
        // response reflects the STORED set, not the request. One indexed one-chore query per mutation (NOT the
        // board N+1 concern) — each mutation handler already injects the factory.
        await using var context = await dbFactory.CreateDbContextAsync(ct);
        var roomIds = await ChoreRoomMembership.LoadMembershipsForChoreAsync(context, householdId, chore.ChoreId, ct);
        return boardService.ProjectChore(chore, timeProvider.GetUtcNow().UtcDateTime, timeZone, roomIds);
    }

    // ─── Request DTOs ───────────────────────────────────────────────────────────────

    /// <summary>The client's xmin token for an optimistic-concurrency-checked mutation (M7/M12).</summary>
    public sealed record VersionRequest(uint Version);

    /// <summary>Add a checklist item (Phase 14). Versionless — no concurrency token.</summary>
    public sealed record CreateSubtaskRequest(string Title);

    /// <summary>Patch a checklist item (Phase 14). Only the non-null fields apply. Versionless.</summary>
    public sealed record UpdateSubtaskRequest(string? Title, bool? IsDone, int? SortOrder);

    /// <summary>Re-order a chore's checklist — the new order as a full list of subtask ids. Versionless.</summary>
    public sealed record ReorderSubtasksRequest(List<int> OrderedSubtaskIds);

    public sealed record HandOffRequest(int? TargetUserId, uint Version);

    public sealed record CompleteRequest(
        [Display(Name = "Note"), MaxTextLength(FieldLengths.ChoreCompletion.Note)] string? Note,
        string? PhotoPath,
        uint Version,
        IReadOnlyList<int>? ParticipantUserIds = null);

    /// <summary>
    /// PATCH /{id}/snooze body. Supply EXACTLY one of <see cref="Days"/> / <see cref="Until"/> — or NEITHER to
    /// un-snooze; supplying both is rejected (400). The server resolves the floor in the household timezone
    /// (MN4). <see cref="Version"/> is the xmin token and MUST be in the body (a missing/0 version → spurious
    /// 409).
    /// </summary>
    public sealed record SnoozeRequest(int? Days, DateOnly? Until, uint Version);

    /// <summary>Add a named member to a multi-person chore's roster (Assigned). Subject = the member to add.</summary>
    public sealed record AssignRosterRequest(int SubjectUserId, uint Version);

    /// <summary>Leave/remove from a roster. Null SubjectUserId ⇒ the caller leaves; a non-null subject
    /// (removing someone else) requires the caller be the chore creator/owner.</summary>
    public sealed record LeaveRosterRequest(int? SubjectUserId, uint Version);

    public sealed record DefaultViewRequest(string? View);

    /// <summary>
    /// PATCH /me/capacity request body (Phase 15 WP-04, D2). The UI always sends one of
    /// <c>{Full, Reduced, Minimal}</c>; a non-null tier outside <see cref="CapacityTier.All"/> is rejected
    /// (400, never coerced). There is no clear-to-null client path.
    /// </summary>
    public sealed record CapacityRequest(string? Tier);

    /// <summary>
    /// PUT /digest-settings request body (v1.1 WP-06). Enums bind/serialize camelCase via the global
    /// <c>JsonStringEnumConverter(CamelCase)</c>: <c>cadence:"weekly"</c>, <c>sendDayOfWeek:"sunday"|…|"saturday"</c>.
    /// <para>
    /// <b>Tri-state webhook (frozen contract — WP-11 mirrors this exactly):</b> the <c>webhookUrl</c> property
    /// is nullable and defaults to <c>null</c>, but JSON cannot distinguish "absent" from "explicit null", so
    /// an explicit <c>webhookAction</c> discriminator carries the intent:
    /// <list type="bullet">
    ///   <item><description><c>webhookAction:"keep"</c> (or omitted/unknown) ⇒ leave the stored webhook
    ///   unchanged (<c>WebhookProvided = false</c>).</description></item>
    ///   <item><description><c>webhookAction:"set"</c> ⇒ replace/encrypt with <c>webhookUrl</c>
    ///   (<c>WebhookProvided = true</c>, value = the supplied string; an empty string is treated as a clear by
    ///   the service, and anything else must be a Discord webhook URL (<c>DiscordWebhookUrl</c>) or it is a 400 —
    ///   whitespace included).</description></item>
    ///   <item><description><c>webhookAction:"clear"</c> ⇒ clear the stored webhook
    ///   (<c>WebhookProvided = true, WebhookUrl = null</c>).</description></item>
    /// </list>
    /// </summary>
    public sealed record DigestSettingsRequest(
        bool Enabled,
        DigestCadence Cadence,
        DayOfWeek SendDayOfWeek,
        int SendHourLocal,
        string? WebhookAction = null,
        string? WebhookUrl = null)
    {
        public DigestSettingsUpdate ToUpdate()
        {
            var action = WebhookAction?.Trim().ToLowerInvariant();
            return action switch
            {
                "set" => new DigestSettingsUpdate(
                    Enabled, Cadence, SendDayOfWeek, SendHourLocal,
                    WebhookProvided: true, WebhookUrl: WebhookUrl),
                "clear" => new DigestSettingsUpdate(
                    Enabled, Cadence, SendDayOfWeek, SendHourLocal,
                    WebhookProvided: true, WebhookUrl: null),
                // "keep", null, or anything unknown ⇒ leave the stored webhook untouched.
                _ => new DigestSettingsUpdate(
                    Enabled, Cadence, SendDayOfWeek, SendHourLocal,
                    WebhookProvided: false, WebhookUrl: null),
            };
        }
    }

    public sealed record CreateChoreRequest(
        [Display(Name = "Chore name"), RequiredText, MaxTextLength(FieldLengths.Chore.Name)] string Name,
        [Display(Name = "Description"), MaxTextLength(FieldLengths.Chore.Description)] string? Description,
        RecurrenceMode RecurrenceMode,
        int? IntervalDays,
        DateOnly? AnchorDate,
        ChoreDaysOfWeek? DaysOfWeek,
        int? DayOfMonth,
        EffortTier EffortTier,
        int? OwnerUserId,
        int? AssigneeUserId,
        string? PhotoPath,
        [Display(Name = "Icon"), MaxTextLength(FieldLengths.Chore.Icon)] string? Icon = null,
        int RequiredCount = 1,
        IReadOnlyList<int>? AssignedUserIds = null,
        DateOnly? SnoozedUntil = null,
        // Multi-room membership set (Phase 13) — the sole room input (the legacy single roomId was removed in
        // WP-08). Not fixture-guarded — the svelte-check gate + the service tests are the backstop.
        IReadOnlyList<int>? RoomIds = null,
        string? RequestId = null)
    {
        public CreateChoreCommand ToCommand() => new(
            Name,
            Description,
            RecurrenceMode,
            IntervalDays,
            AnchorDate,
            DaysOfWeek,
            DayOfMonth,
            EffortTier,
            OwnerUserId,
            AssigneeUserId,
            PhotoPath,
            Icon ?? string.Empty,
            RequiredCount,
            AssignedUserIds,
            SnoozedUntil,
            RoomIds);
    }

    public sealed record UpdateChoreRequest(
        [Display(Name = "Chore name"), RequiredText, MaxTextLength(FieldLengths.Chore.Name)] string Name,
        [Display(Name = "Description"), MaxTextLength(FieldLengths.Chore.Description)] string? Description,
        RecurrenceMode RecurrenceMode,
        int? IntervalDays,
        DateOnly? AnchorDate,
        ChoreDaysOfWeek? DaysOfWeek,
        int? DayOfMonth,
        EffortTier EffortTier,
        int? OwnerUserId,
        string? PhotoPath,
        uint Version,
        [Display(Name = "Icon"), MaxTextLength(FieldLengths.Chore.Icon)] string? Icon = null,
        int RequiredCount = 1,
        DateOnly? SnoozedUntil = null,
        // Multi-room membership set (Phase 13) — the sole room input (legacy single roomId removed in WP-08).
        // null = PRESERVE existing memberships; [] clears to General.
        IReadOnlyList<int>? RoomIds = null)
    {
        public UpdateChoreCommand ToCommand() => new(
            Name,
            Description,
            RecurrenceMode,
            IntervalDays,
            AnchorDate,
            DaysOfWeek,
            DayOfMonth,
            EffortTier,
            OwnerUserId,
            PhotoPath,
            Icon ?? string.Empty,
            RequiredCount,
            SnoozedUntil,
            RoomIds);
    }
}
