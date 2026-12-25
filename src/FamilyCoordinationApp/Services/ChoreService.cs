using Microsoft.EntityFrameworkCore;
using FamilyCoordinationApp.Data;
using FamilyCoordinationApp.Data.Entities;
using FamilyCoordinationApp.Services.Interfaces;

namespace FamilyCoordinationApp.Services;

/// <summary>
/// Writes + the claim state machine for chores (WP-04). One short-lived <see cref="ApplicationDbContext"/>
/// per op (M2); every query/mutation is scoped to the caller's household by the "Tenant" query filter and the
/// central write step (M1; WP-05 removed the predicates on the <c>householdId</c> argument). Timestamps are written as UTC <see cref="DateTime"/> (Kind=Utc, M10) from the injected
/// <see cref="TimeProvider"/>. Staleness math is delegated to <see cref="ChoreStatusCalculator"/> (WP-02) —
/// this service computes no decay colors of its own. No <c>BackgroundService</c>: auto-release is lazy
/// compute + materialize, triggered on the next mutation that touches a chore (MN1/D7).
/// <para><b>Recurrence advance on completion is derived, not stored</b> (per the WP): there is no stored
/// <c>NextDueAt</c> column — completion only sets <c>LastCompletedAt</c> (and Status=Done for OneOff). The
/// next-due derivation lives in <see cref="ChoreStatusCalculator"/> and runs on read (WP-05), so this
/// service needs no <see cref="TimeZoneInfo"/>: UTC storage + tz-agnostic staleness only.</para>
/// </summary>
public class ChoreService(
    IDbContextFactory<ApplicationDbContext> dbFactory,
    ChoreStatusCalculator calculator,
    IImageService imageService,
    TimeProvider timeProvider,
    ILogger<ChoreService> logger,
    IKeyAllocator keys) : IChoreService
{
    private DateTime UtcNow() => timeProvider.GetUtcNow().UtcDateTime;

    // ------------------------------------------------------------------ CRUD

    public async Task<Chore> CreateChoreAsync(int householdId, int actorUserId, CreateChoreCommand cmd, CancellationToken cancellationToken = default)
    {
        ValidateName(cmd.Name);
        ValidateRecurrence(cmd.RecurrenceMode, cmd.IntervalDays, cmd.DaysOfWeek, cmd.DayOfMonth);
        ValidateRequiredCount(cmd.RequiredCount);

        var now = UtcNow();

        return await keys.InsertAsync(
            "Chore",
            async (attempt) =>
            {
                await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);

                // A non-null assignee at creation must be an enabled member (M1). X=1 only — a multi-person chore
                // (RequiredCount>1) ignores AssigneeUserId and seeds its named roster from AssignedUserIds.
                if (cmd.RequiredCount == 1 && cmd.AssigneeUserId is { } assigneeId)
                {
                    await HouseholdMembership.EnsureAssignableAsync(context, householdId, assigneeId, cancellationToken);
                }

                // A non-null owner must be an enabled member too (M1). The write step checks HouseholdId only, not
                // user references, so without this another household's user id would be stored as the owner.
                if (cmd.OwnerUserId is { } ownerId)
                {
                    await HouseholdMembership.EnsureAssignableAsync(context, householdId, ownerId, cancellationToken);
                }

                // Resolve the desired room membership set (Phase 13). On create: the roomIds set, or General
                // (no memberships) when null/empty. Validate every id is a room in the household (M1/M6 —
                // ChoreValidationException → 400 with a body at the endpoint).
                var desiredRoomIds = ResolveDesiredRoomIds(cmd.RoomIds, forUpdate: false)!;
                await EnsureRoomsExistAsync(context, householdId, desiredRoomIds, cancellationToken);

                var chore = new Chore
                {
                    HouseholdId = householdId,
                    ChoreId = await keys.NextKeyAsync(context.Chores, c => c.ChoreId, cancellationToken),
                    Name = cmd.Name.Trim(),
                    Description = string.IsNullOrWhiteSpace(cmd.Description) ? null : cmd.Description.Trim(),
                    Icon = cmd.Icon ?? string.Empty,
                    RecurrenceMode = cmd.RecurrenceMode,
                    IntervalDays = cmd.IntervalDays,
                    AnchorDate = cmd.AnchorDate,
                    DaysOfWeek = cmd.DaysOfWeek,
                    DayOfMonth = cmd.DayOfMonth,
                    SnoozedUntil = cmd.SnoozedUntil,   // first-due floor (null = due now)
                    EffortTier = cmd.EffortTier,
                    EffortPoints = ChoreEffort.PointsFor(cmd.EffortTier),
                    RequiredCount = cmd.RequiredCount,
                    Status = ChoreStatus.Active,
                    EnteredByUserId = actorUserId,
                    OwnerUserId = cmd.OwnerUserId,
                    PhotoPath = cmd.PhotoPath,
                    CreatedAt = now,
                    LastCompletedAt = null
                };

                // Assignment: X=1 uses the single-holder trio (today's behavior); X>1 leaves the trio on the
                // pile and seeds its named roster from AssignedUserIds via participation events (D3/D8).
                if (chore.RequiredCount == 1 && cmd.AssigneeUserId is { } assignee)
                {
                    SetAssigned(chore, assignee, now);
                }
                else
                {
                    ClearToPile(chore);
                }

                context.Chores.Add(chore);
                AppendEvent(context, chore, ChoreEventType.Created, actorUserId, targetUserId: null, now);
                if (chore.SnoozedUntil is { } firstDue)
                {
                    AppendSnoozeEvent(context, chore, actorUserId, firstDue, now); // or Look back calls the days before it missed
                }

                // Multi-person named roster seed (D8): one Assigned event per member (validated, deduped). The
                // events save in the SAME transaction as the chore, so the (HouseholdId, ChoreId) FK resolves.
                if (chore.RequiredCount > 1 && cmd.AssignedUserIds is { Count: > 0 } assignedUserIds)
                {
                    foreach (var memberId in assignedUserIds.Distinct())
                    {
                        await HouseholdMembership.EnsureAssignableAsync(context, householdId, memberId, cancellationToken);
                        AppendParticipation(context, chore, ChoreParticipationType.Assigned, memberId, actorUserId, now);
                    }
                }

                // Write the ChoreRoom membership rows for the resolved set (ChoreId is known — allocated above — so
                // this saves in the same transaction; EF orders the chore insert before its memberships).
                await ChoreRoomMembership.ReconcileMembershipsAsync(context, householdId, chore.ChoreId, desiredRoomIds, cancellationToken);

                await context.SaveChangesAsync(cancellationToken);

                logger.LogInformation("Created Chore {ChoreId} for household {HouseholdId}", chore.ChoreId, householdId);
                return chore;
            });
    }

    public async Task<Chore> UpdateChoreAsync(int householdId, int choreId, UpdateChoreCommand cmd, uint version, CancellationToken cancellationToken = default, int? actorUserId = null)
    {
        ValidateName(cmd.Name);
        ValidateRecurrence(cmd.RecurrenceMode, cmd.IntervalDays, cmd.DaysOfWeek, cmd.DayOfMonth);
        ValidateRequiredCount(cmd.RequiredCount);

        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);
        var chore = await LoadChoreAsync(context, householdId, choreId, cancellationToken);
        var previousRequiredCount = chore.RequiredCount;
        var previousFloor = chore.SnoozedUntil;

        // A non-null owner must be a member (M1), checked before the photo delete below so a rejected edit
        // leaves the chore's photo on disk. A NEW owner must also be enabled; an unchanged one is not re-judged,
        // because the edit sheet re-sends the current owner on every save and a member disabled since must not make
        // the chore uneditable.
        if (cmd.OwnerUserId is { } ownerId)
        {
            if (ownerId == chore.OwnerUserId)
            {
                await HouseholdMembership.EnsureMemberAsync(context, householdId, ownerId, cancellationToken);
            }
            else
            {
                await HouseholdMembership.EnsureAssignableAsync(context, householdId, ownerId, cancellationToken);
            }
        }

        // Delete-on-replace for the photo (M8) — drop the old file when the path changes.
        if (!string.Equals(chore.PhotoPath, cmd.PhotoPath, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(chore.PhotoPath))
        {
            await imageService.DeleteImageAsync(chore.PhotoPath, householdId, cancellationToken);
        }

        chore.Name = cmd.Name.Trim();
        chore.Description = string.IsNullOrWhiteSpace(cmd.Description) ? null : cmd.Description.Trim();
        chore.Icon = cmd.Icon ?? string.Empty;
        // Room membership (Phase 13). null RoomIds = PRESERVE (no-op); [] clears to General; a set replaces.
        var desiredRoomIds = ResolveDesiredRoomIds(cmd.RoomIds, forUpdate: true);
        if (desiredRoomIds is not null)
        {
            await EnsureRoomsExistAsync(context, householdId, desiredRoomIds, cancellationToken);
            await ChoreRoomMembership.ReconcileMembershipsAsync(context, householdId, choreId, desiredRoomIds, cancellationToken);
        }
        chore.RecurrenceMode = cmd.RecurrenceMode;
        chore.IntervalDays = cmd.IntervalDays;
        chore.AnchorDate = cmd.AnchorDate;
        chore.DaysOfWeek = cmd.DaysOfWeek;
        chore.DayOfMonth = cmd.DayOfMonth;
        if (chore.SnoozedUntil != cmd.SnoozedUntil)
        {
            AppendSnoozeEvent(context, chore, actorUserId ?? chore.EnteredByUserId, cmd.SnoozedUntil, UtcNow());
        }
        chore.SnoozedUntil = cmd.SnoozedUntil;   // edit-sheet "next due" (omitting this silently drops it on save)
        chore.EffortTier = cmd.EffortTier;
        chore.EffortPoints = ChoreEffort.PointsFor(cmd.EffortTier);
        chore.RequiredCount = cmd.RequiredCount;
        chore.OwnerUserId = cmd.OwnerUserId;
        chore.PhotoPath = cmd.PhotoPath;
        // Assignment is otherwise NOT touched by an edit (it moves via claim/drop/hand-off/complete) — EXCEPT
        // when RequiredCount crosses the single↔multi boundary (D9), which migrates the representation.
        if (previousRequiredCount == 1 && cmd.RequiredCount > 1)
        {
            // 1 → N: preserve a lone trio assignee as an Assigned roster member, then free the trio to the pile.
            if (chore.AssigneeUserId is { } heldBy && chore.AssignmentKind != AssignmentKind.None)
            {
                AppendParticipation(context, chore, ChoreParticipationType.Assigned, heldBy, heldBy, UtcNow());
            }
            ClearToPile(chore);
        }
        else if (previousRequiredCount > 1 && cmd.RequiredCount == 1)
        {
            // N → 1: back to single-person; clear the (already-None) trio to the pile. Dormant participation
            // events are simply ignored by the X=1 read path (D3).
            ClearToPile(chore);
        }

        // Fewer people needed than before: if that many have already done their part, the turn is finished. Without
        // this it stays due, and the people who did it can't finish it ("You've already marked your part").
        if (cmd.RequiredCount < previousRequiredCount)
        {
            var parts = (await context.ChoreCompletions.Where(cc => cc.ChoreId == choreId).ToListAsync(cancellationToken))
                .Where(cc => chore.LastCompletedAt is null || cc.CompletedAt > chore.LastCompletedAt)
                .ToList();
            if (ChoreCompletionProgress.IsSatisfied(ChoreCompletionProgress.DistinctContributorsSince(parts, chore.LastCompletedAt).Count, cmd.RequiredCount))
            {
                var last = parts.MaxBy(cc => cc.CompletedAt)!;
                var newFloor = cmd.SnoozedUntil != previousFloor;
                if (newFloor)
                {
                    chore.SnoozedUntil = null; // logged above; don't log it as cleared
                }
                await AdvanceSatisfiedAsync(context, chore, last.CompletedByUserId, last.CompletedAt, UtcNow(), cancellationToken);
                if (newFloor)
                {
                    chore.SnoozedUntil = cmd.SnoozedUntil; // a new date picked in this same edit still counts
                }
            }
        }

        await context.SaveWithConcurrencyAsync(chore, version, cancellationToken);
        logger.LogInformation("Updated Chore {ChoreId} for household {HouseholdId}", choreId, householdId);
        return chore;
    }

    public async Task DeleteChoreAsync(int householdId, int choreId, uint version, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);
        var chore = await LoadChoreAsync(context, householdId, choreId, cancellationToken);

        // Delete the chore's photo from disk before removing the row (M8 — EF cascade does not touch the
        // filesystem). No-op safe when PhotoPath is null/empty.
        if (!string.IsNullOrWhiteSpace(chore.PhotoPath))
        {
            await imageService.DeleteImageAsync(chore.PhotoPath, householdId, cancellationToken);
        }

        // Remove the chore's room memberships FIRST (M4). The ChoreRoom→Chore FK is ClientNoAction (WP-01),
        // so Postgres will NOT cascade; without this, deleting any chore that ever had a room membership
        // throws FK 23503 → 500. The WP-01 backfill makes this live immediately.
        var memberships = await context.ChoreRooms
            .Where(cr => cr.ChoreId == choreId)
            .ToListAsync(cancellationToken);
        context.ChoreRooms.RemoveRange(memberships);

        context.Chores.Remove(chore);
        await context.SaveWithConcurrencyAsync(chore, version, cancellationToken);
        logger.LogInformation("Deleted Chore {ChoreId} for household {HouseholdId}", choreId, householdId);
    }

    // -------------------------------------------------------- claim state machine

    public async Task<Chore> ClaimAsync(int householdId, int choreId, int actorUserId, uint version, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);
        var chore = await LoadChoreAsync(context, householdId, choreId, cancellationToken);
        var now = UtcNow();

        // Lazy auto-release (D7): if the current hold is a stale self-claim, free it to the pile first so
        // this claim can proceed. A deliberately-Assigned chore is NEVER auto-released (the D6 guard).
        MaterializeAutoReleaseIfStale(context, chore, now);

        // Precondition: the chore must be on the pile to claim it (MN8 — reject claiming a held chore).
        if (chore.AssigneeUserId is not null)
        {
            throw new ChoreValidationException(
                $"Chore {choreId} is already held by user {chore.AssigneeUserId} ({chore.AssignmentKind}); cannot claim.");
        }

        SetClaimed(chore, actorUserId, now);
        AppendEvent(context, chore, ChoreEventType.Claimed, actorUserId, targetUserId: null, now);

        await context.SaveWithConcurrencyAsync(chore, version, cancellationToken);
        logger.LogInformation("Chore {ChoreId} claimed by user {UserId} (household {HouseholdId})", choreId, actorUserId, householdId);
        return chore;
    }

    public async Task<Chore> TakeAsync(int householdId, int choreId, int actorUserId, uint version, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);
        var chore = await LoadChoreAsync(context, householdId, choreId, cancellationToken);
        var now = UtcNow();

        // "Take it" (covering for someone out/sick): grab the chore as a self-CLAIM regardless of who holds
        // it, silently displacing any current holder (no coordination — mirrors hand-off's no-roles model).
        // Unlike ClaimAsync (pile-only, MN8) Take is allowed to displace; unlike hand-off-to-self it lands a
        // Claimed (not a sticky Assigned), so a recurring chore returns to the pile after the taker completes
        // it. A stale prior claim still materializes its auto-release event first (records the lapsed claimer,
        // M16) before the new self-claim overwrites the trio.
        MaterializeAutoReleaseIfStale(context, chore, now);

        SetClaimed(chore, actorUserId, now);
        AppendEvent(context, chore, ChoreEventType.Claimed, actorUserId, targetUserId: null, now);

        await context.SaveWithConcurrencyAsync(chore, version, cancellationToken);
        logger.LogInformation("Chore {ChoreId} taken (self-claim) by user {UserId} (household {HouseholdId})", choreId, actorUserId, householdId);
        return chore;
    }

    public async Task<Chore> DropAsync(int householdId, int choreId, int actorUserId, uint version, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);
        var chore = await LoadChoreAsync(context, householdId, choreId, cancellationToken);
        var now = UtcNow();

        MaterializeAutoReleaseIfStale(context, chore, now);

        // Drop is Claimed-only and holder-only (council M9, MN8): a deliberately-Assigned chore is freed via
        // hand-off, not drop; you can only drop a claim you actually hold.
        if (chore.AssignmentKind != AssignmentKind.Claimed || chore.AssigneeUserId != actorUserId)
        {
            throw new ChoreValidationException(
                $"User {actorUserId} cannot drop chore {choreId}: it is not a self-claim held by this user " +
                $"(kind={chore.AssignmentKind}, assignee={chore.AssigneeUserId?.ToString() ?? "none"}).");
        }

        ClearToPile(chore);
        AppendEvent(context, chore, ChoreEventType.Dropped, actorUserId, targetUserId: null, now);

        await context.SaveWithConcurrencyAsync(chore, version, cancellationToken);
        logger.LogInformation("Chore {ChoreId} dropped by user {UserId} (household {HouseholdId})", choreId, actorUserId, householdId);
        return chore;
    }

    public async Task<Chore> HandOffAsync(int householdId, int choreId, int actorUserId, int? targetUserId, uint version, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);
        var chore = await LoadChoreAsync(context, householdId, choreId, cancellationToken);
        var now = UtcNow();

        MaterializeAutoReleaseIfStale(context, chore, now);

        if (targetUserId is { } target)
        {
            // Hand to an enabled household member => deliberate Assigned (council M9; anyone can reassign, no roles).
            await HouseholdMembership.EnsureAssignableAsync(context, householdId, target, cancellationToken);
            SetAssigned(chore, target, now);
        }
        else
        {
            // null target => return to the pile (the stuck-Assigned escape hatch, council M9).
            ClearToPile(chore);
        }

        AppendEvent(context, chore, ChoreEventType.HandedOff, actorUserId, targetUserId, now);

        await context.SaveWithConcurrencyAsync(chore, version, cancellationToken);
        logger.LogInformation("Chore {ChoreId} handed off by user {ActorId} to {Target} (household {HouseholdId})",
            choreId, actorUserId, targetUserId?.ToString() ?? "pile", householdId);
        return chore;
    }

    public async Task<Chore> CompleteAsync(int householdId, int choreId, int actorUserId, string? note, string? photoPath, IReadOnlyList<int>? participantUserIds, uint version, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);
        var chore = await LoadChoreAsync(context, householdId, choreId, cancellationToken);
        var now = UtcNow();

        // A finished one-off has no next occurrence: a second Done would log it, and its points, again.
        if (chore.Status == ChoreStatus.Done)
        {
            throw new ChoreValidationException("That chore is already done.");
        }

        // Auto-release a stale claim first so the post-complete pile/keep decision uses the true state.
        // (A stale claim that the completer is now satisfying is released to the pile, then the recurring
        // chore stays on the pile after completion — consistent with D7.)
        MaterializeAutoReleaseIfStale(context, chore, now);

        // Resolve the contributor set for THIS call: the actor plus any named participants (D7 name-others).
        // Each named member is validated for household membership (HouseholdMembership, M1); a disabled member
        // may still be credited, since crediting records work done rather than assigning new work. The set dedupes
        // within the call.
        var candidates = new HashSet<int> { actorUserId };
        if (participantUserIds is not null)
        {
            foreach (var participantId in participantUserIds)
            {
                candidates.Add(participantId);
            }
        }

        foreach (var candidateId in candidates)
        {
            await HouseholdMembership.EnsureMemberAsync(context, householdId, candidateId, cancellationToken);
        }

        // Prior distinct contributors toward the CURRENT open occurrence (rows after LastCompletedAt, M7 —
        // filtered by ChoreId; the Tenant filter scopes the household). The count is derived, never stored (M5/MN6).
        var priorCompletions = await context.ChoreCompletions
            .Where(cc => cc.ChoreId == choreId)
            .ToListAsync(cancellationToken);
        var priorSet = ChoreCompletionProgress.DistinctContributorsSince(priorCompletions, chore.LastCompletedAt);

        // Only members not already counted toward the current occurrence add anything (D6 distinctness).
        var newContributors = candidates.Where(id => !priorSet.Contains(id)).ToHashSet();

        // Nothing this call would add => reject (D6). Critically, an actor already in priorSet who names a
        // NEW participant has a non-empty newContributors set and does NOT throw (D7 escape hatch).
        if (newContributors.Count == 0)
        {
            throw new ChoreValidationException("You've already marked your part — waiting on the others.");
        }

        // Write one ChoreCompletion per newly-contributing member — full effort points each (D5). The
        // note/photo attach to the actor's OWN row iff the actor is newly contributing; otherwise discarded.
        foreach (var contributorId in newContributors)
        {
            var attachActorPayload = contributorId == actorUserId;
            context.ChoreCompletions.Add(new ChoreCompletion
            {
                ChoreId = choreId,
                CompletedByUserId = contributorId,   // council M8 — the completer, even if a different user held it
                CompletedAt = now,
                EffortPointsSnapshot = chore.EffortPoints,
                Note = attachActorPayload && !string.IsNullOrWhiteSpace(note) ? note.Trim() : null,
                PhotoPath = attachActorPayload ? photoPath : null
            });
        }

        var newDistinctCount = priorSet.Count + newContributors.Count;

        // Every contribution (partial OR final) stamps LastContributionAt and FORCES the row UPDATE so the
        // xmin concurrency check always fires (D3/M4). EF emits no UPDATE for a row with no changed scalar,
        // and a same-tick / fixed-clock `now` could equal the existing value — so mark it modified
        // explicitly. Without this, two racing partials can both skip the UPDATE, never serialize, and wedge
        // the chore at "N of N, not advanced" (E2). LOAD-BEARING — do not remove.
        chore.LastContributionAt = now;
        context.Entry(chore).Property(c => c.LastContributionAt).IsModified = true;

        if (ChoreCompletionProgress.IsSatisfied(newDistinctCount, chore.RequiredCount))
        {
            await AdvanceSatisfiedAsync(context, chore, actorUserId, now, now, cancellationToken);
        }
        // Else (partial): leave LastCompletedAt, Status, and the assignment trio untouched (D4) — only the
        // ChoreCompletion rows + LastContributionAt above were written.

        await context.SaveWithConcurrencyAsync(chore, version, cancellationToken);
        logger.LogInformation(
            "Chore {ChoreId} contribution by user {UserId} (+{New} contributor(s), {Distinct} of {Required}) (household {HouseholdId})",
            choreId, actorUserId, newContributors.Count, newDistinctCount, chore.RequiredCount, householdId);
        return chore;
    }

    /// <summary>
    /// The turn was finished at <paramref name="finishedAt"/>: stamp it, clear the snooze (logged at
    /// <paramref name="now"/>, or a snooze set since the finish would still read as running), and reset for the next one.
    /// </summary>
    private static async Task AdvanceSatisfiedAsync(ApplicationDbContext context, Chore chore, int actorUserId, DateTime finishedAt, DateTime now, CancellationToken cancellationToken)
    {
        chore.LastCompletedAt = finishedAt;

        // Clear any snooze floor on a satisfying completion (D9) — BEFORE the OneOff-vs-recurring fork so it
        // applies to ALL modes (a OneOff completion clears it too). MN3: ONLY a satisfying completion clears
        // it; snooze expiry never does. Log the clear in the append-only snooze history (Phase 15), but ONLY
        // when there was an actual floor to clear — else every satisfying completion would spam a no-op clear.
        if (chore.SnoozedUntil is not null)
        {
            AppendSnoozeEvent(context, chore, actorUserId, snoozedUntil: null, now);
        }
        chore.SnoozedUntil = null;

        if (chore.RecurrenceMode == RecurrenceMode.OneOff)
        {
            // OneOff: lifecycle terminates. The board (WP-05) excludes Done chores.
            chore.Status = ChoreStatus.Done;
        }
        // Flexible/Fixed: recurrence advance is DERIVED, not stored. Flexible decays off the new
        // LastCompletedAt; Fixed derives the next slot from the unchanged AnchorDate/cadence — we mutate
        // NO recurrence field here (do not rewrite AnchorDate). The calculator owns the next-due derivation.

        // Post-completion assignment: a recurring chore held by a self-claim returns to the pile so it is
        // up-for-grabs again; a deliberately-Assigned chore keeps its sticky assignee.
        if (chore.RecurrenceMode != RecurrenceMode.OneOff && chore.AssignmentKind == AssignmentKind.Claimed)
        {
            ClearToPile(chore);
        }

        // Phase-14 checklist reset: each occurrence of a recurring chore gets a fresh checklist, so on the
        // SATISFYING completion we clear every checked subtask back to IsDone=false. OneOff is skipped (its
        // lifecycle terminates). These updates ride the SAME SaveWithConcurrencyAsync below — no separate
        // save, and Chore.Version is untouched (subtasks are versionless / last-write-wins).
        if (chore.RecurrenceMode != RecurrenceMode.OneOff)
        {
            var doneSubtasks = await context.ChoreSubtasks
                .Where(s => s.ChoreId == chore.ChoreId && s.IsDone)
                .ToListAsync(cancellationToken);
            foreach (var subtask in doneSubtasks)
            {
                // A fresh occurrence ⇒ clear the done flag AND the "who ticked it" actor stamp
                // (per-occurrence invariant: actor non-null IFF IsDone==true).
                subtask.IsDone = false;
                subtask.CompletedByUserId = null;
                subtask.CompletedAt = null;
            }
        }
    }

    public async Task<Chore> SnoozeAsync(int householdId, int choreId, int actorUserId, DateOnly? until, uint version, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);
        var chore = await LoadChoreAsync(context, householdId, choreId, cancellationToken);

        // Set or clear the snooze floor (until == null ⇒ un-snooze). The ONLY chore field changed: no
        // assignment-trio touch (D11), no recurrence mutation (MN1), no ChoreCompletion written and
        // LastCompletedAt untouched (M6). The scalar change drives the xmin UPDATE so SaveWithConcurrencyAsync
        // surfaces a stale token as a 409 (mirrors the rest of the claim machine).
        var previous = chore.SnoozedUntil;
        chore.SnoozedUntil = until;

        // Append-only snooze log (Phase 15): record the transition so history can later label a missed beat
        // snoozed-vs-slipped and narrate re-snoozes. Only on an ACTUAL change — a no-op re-snooze to the same
        // date, or clearing an already-un-snoozed chore, writes nothing.
        if (previous != until)
        {
            AppendSnoozeEvent(context, chore, actorUserId, until, UtcNow());
        }

        await context.SaveWithConcurrencyAsync(chore, version, cancellationToken);
        logger.LogInformation("Chore {ChoreId} snooze {Action} (household {HouseholdId})",
            choreId, until is { } u ? $"set to {u:yyyy-MM-dd}" : "cleared", householdId);
        return chore;
    }

    public async Task<Chore> KeepAsync(int householdId, int choreId, int actorUserId, uint version, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);
        var chore = await LoadChoreAsync(context, householdId, choreId, cancellationToken);
        if (chore.RecurrenceMode != RecurrenceMode.OneOff || chore.Status != ChoreStatus.Active)
        {
            throw new ChoreValidationException("Only an open one-off chore can be kept.");
        }

        // Nothing on the chore changes, so force the UPDATE that checks its version: an answer given to an older
        // copy is a conflict. It goes first and holds the row, so a delete at the same moment is a conflict too
        // instead of leaving the history row without its chore.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        context.Entry(chore).Property(c => c.SnoozedUntil).IsModified = true;
        await context.SaveWithConcurrencyAsync(chore, version, cancellationToken);
        AppendSnoozeEvent(context, chore, actorUserId, chore.SnoozedUntil, UtcNow());
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Chore {ChoreId} kept (household {HouseholdId})", choreId, householdId);
        return chore;
    }

    // -------------------------------------------------------- roster (multi-person named soft roster, rework)

    public async Task<Chore> AssignToRosterAsync(int householdId, int choreId, int actorUserId, int subjectUserId, uint version, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);
        var chore = await LoadChoreAsync(context, householdId, choreId, cancellationToken);
        EnsureMultiPerson(chore);
        await HouseholdMembership.EnsureAssignableAsync(context, householdId, subjectUserId, cancellationToken);

        var now = UtcNow();
        AppendParticipation(context, chore, ChoreParticipationType.Assigned, subjectUserId, actorUserId, now);
        MarkChoreTouched(context, chore, now);

        await context.SaveWithConcurrencyAsync(chore, version, cancellationToken);
        logger.LogInformation("Chore {ChoreId} roster: user {Subject} assigned by {Actor} (household {HouseholdId})",
            choreId, subjectUserId, actorUserId, householdId);
        return chore;
    }

    public async Task<Chore> CommitToRosterAsync(int householdId, int choreId, int actorUserId, uint version, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);
        var chore = await LoadChoreAsync(context, householdId, choreId, cancellationToken);
        EnsureMultiPerson(chore);
        // The caller is a resolved household member; assert defensively (M1).
        await HouseholdMembership.EnsureMemberAsync(context, householdId, actorUserId, cancellationToken);

        var now = UtcNow();
        AppendParticipation(context, chore, ChoreParticipationType.Committed, actorUserId, actorUserId, now);
        MarkChoreTouched(context, chore, now);

        await context.SaveWithConcurrencyAsync(chore, version, cancellationToken);
        logger.LogInformation("Chore {ChoreId} roster: user {UserId} committed (household {HouseholdId})",
            choreId, actorUserId, householdId);
        return chore;
    }

    public async Task<Chore> LeaveRosterAsync(int householdId, int choreId, int actorUserId, int? subjectUserId, uint version, CancellationToken cancellationToken = default)
    {
        await using var context = await dbFactory.CreateDbContextAsync(cancellationToken);
        var chore = await LoadChoreAsync(context, householdId, choreId, cancellationToken);
        EnsureMultiPerson(chore);

        var subject = subjectUserId ?? actorUserId;
        if (subject != actorUserId)
        {
            // Removing SOMEONE ELSE requires the actor be the chore creator or owner (non-punitive default:
            // anyone may remove themselves; only the owner/creator may remove others).
            if (actorUserId != chore.EnteredByUserId && actorUserId != chore.OwnerUserId)
            {
                throw new ChoreValidationException(
                    $"User {actorUserId} cannot remove user {subject} from chore {choreId}'s roster " +
                    "(only the creator or owner may remove others).");
            }
            // Membership only: removing a member disabled since they joined the roster must still work.
            await HouseholdMembership.EnsureMemberAsync(context, householdId, subject, cancellationToken);
        }

        var now = UtcNow();
        AppendParticipation(context, chore, ChoreParticipationType.Left, subject, actorUserId, now);
        MarkChoreTouched(context, chore, now);

        await context.SaveWithConcurrencyAsync(chore, version, cancellationToken);
        logger.LogInformation("Chore {ChoreId} roster: user {Subject} left (by {Actor}, household {HouseholdId})",
            choreId, subject, actorUserId, householdId);
        return chore;
    }

    // ------------------------------------------------------------ helpers

    /// <summary>
    /// Lazy auto-release (D7, MN1): if <paramref name="chore"/> is a STALE self-claim
    /// (<see cref="ChoreStatusCalculator.IsClaimStale"/>), clear the assignment trio to the pile and append a
    /// <c>ChoreEvent{AutoReleased}</c> whose <c>ActorUserId</c> is the LAPSED claimer (council M16). A
    /// deliberately-<see cref="AssignmentKind.Assigned"/> chore is never released — assignment is durable;
    /// only self-claims lapse. No-op when not stale.
    /// </summary>
    private void MaterializeAutoReleaseIfStale(ApplicationDbContext context, Chore chore, DateTime now)
    {
        if (!calculator.IsClaimStale(chore.AssignmentKind, chore.ClaimedAt, now))
        {
            return;
        }

        var lapsedClaimer = chore.AssigneeUserId;
        ClearToPile(chore);

        // The lapsed claimer is the actor on the AutoReleased event (council M16). AssigneeUserId is
        // guaranteed non-null here (IsClaimStale => Claimed => the invariant holds an assignee), but guard.
        AppendEvent(context, chore, ChoreEventType.AutoReleased, lapsedClaimer ?? chore.EnteredByUserId, targetUserId: null, now);

        logger.LogInformation("Chore {ChoreId} auto-released from stale claim by user {UserId} (household {HouseholdId})",
            chore.ChoreId, lapsedClaimer, chore.HouseholdId);
    }

    /// <summary>Atomically set the assignment trio to a deliberate Assigned state (council M1).</summary>
    private static void SetAssigned(Chore chore, int assigneeUserId, DateTime now)
    {
        chore.AssigneeUserId = assigneeUserId;
        chore.AssignmentKind = AssignmentKind.Assigned;
        chore.ClaimedAt = now;
    }

    /// <summary>Atomically set the assignment trio to a self-Claimed state (council M1).</summary>
    private static void SetClaimed(Chore chore, int claimerUserId, DateTime now)
    {
        chore.AssigneeUserId = claimerUserId;
        chore.AssignmentKind = AssignmentKind.Claimed;
        chore.ClaimedAt = now;
    }

    /// <summary>Atomically clear the assignment trio back to the pile (council M1 — all three together).</summary>
    private static void ClearToPile(Chore chore)
    {
        chore.AssigneeUserId = null;
        chore.AssignmentKind = AssignmentKind.None;
        chore.ClaimedAt = null;
    }

    private static void AppendEvent(ApplicationDbContext context, Chore chore, ChoreEventType type, int actorUserId, int? targetUserId, DateTime now)
    {
        context.ChoreEvents.Add(new ChoreEvent
        {
            ChoreId = chore.ChoreId,
            Type = type,
            ActorUserId = actorUserId,
            TargetUserId = targetUserId,
            At = now
        });
    }

    /// <summary>
    /// Append a snooze-floor transition to the append-only history (Phase 15). <c>SnoozeEventId</c> is
    /// DB-generated; <paramref name="snoozedUntil"/> null ⇒ a CLEAR event. Callers append only on an actual
    /// state change (<see cref="SnoozeAsync"/> and the satisfying-completion clear), except <see cref="KeepAsync"/>,
    /// which states the floor again.
    /// </summary>
    private static void AppendSnoozeEvent(ApplicationDbContext context, Chore chore, int actorUserId, DateOnly? snoozedUntil, DateTime now)
    {
        context.ChoreSnoozeEvents.Add(new ChoreSnoozeEvent
        {
            ChoreId = chore.ChoreId,
            SetByUserId = actorUserId,
            SetAt = now,
            SnoozedUntil = snoozedUntil
        });
    }

    /// <summary>Append a roster participation event (rework). <c>ParticipationEventId</c> is DB-generated.</summary>
    private static void AppendParticipation(ApplicationDbContext context, Chore chore, ChoreParticipationType type, int subjectUserId, int actorUserId, DateTime now)
    {
        context.ChoreParticipationEvents.Add(new ChoreParticipationEvent
        {
            ChoreId = chore.ChoreId,
            Type = type,
            SubjectUserId = subjectUserId,
            ActorUserId = actorUserId,
            At = now
        });
    }

    /// <summary>
    /// Force the xmin UPDATE on every roster write (M3/D6) so concurrent roster mutations serialize on the
    /// single Chore-row frontier — the same discipline as <c>CompleteAsync</c>. EF emits no UPDATE for a row
    /// with no changed scalar (and a same-tick <c>now</c> could equal the stored value), so mark it modified.
    /// </summary>
    private static void MarkChoreTouched(ApplicationDbContext context, Chore chore, DateTime now)
    {
        chore.LastContributionAt = now;
        context.Entry(chore).Property(c => c.LastContributionAt).IsModified = true;
    }

    /// <summary>Reject a roster action on a single-person chore — the roster exists only for X &gt; 1 (D3).</summary>
    private static void EnsureMultiPerson(Chore chore)
    {
        if (chore.RequiredCount <= 1)
        {
            throw new ChoreValidationException(
                $"Chore {chore.ChoreId} is a single-person chore (RequiredCount={chore.RequiredCount}); " +
                "roster actions apply only to multi-person chores.");
        }
    }

    private static async Task<Chore> LoadChoreAsync(ApplicationDbContext context, int householdId, int choreId, CancellationToken cancellationToken)
    {
        // Include the checklist so every mutation response (claim/drop/complete/handoff/edit/roster) projects
        // the chore's actual — and post-reset — subtasks, preventing a blank-checklist flash in the island's
        // optimistic apply. The Unit-1 completion reset mutates these same tracked entities (IsDone=false), so a
        // completion response reflects the unchecked state.
        return await context.Chores
            .Include(c => c.Subtasks)
            .FirstOrDefaultAsync(c => c.ChoreId == choreId, cancellationToken)
            ?? throw new ChoreNotFoundException($"Chore {choreId} not found for household {householdId}.");
    }

    /// <summary>
    /// Resolve the desired room-membership set (Phase 13). A non-null <paramref name="roomIds"/> is the set
    /// (including <c>[]</c> = clear to General); <c>null</c> on update PRESERVES existing memberships (no-op),
    /// while create falls to an empty set (General). Council convergent (codex/carto/gpt): null=preserve,
    /// []=clear.
    /// </summary>
    private static IReadOnlyList<int>? ResolveDesiredRoomIds(IReadOnlyList<int>? roomIds, bool forUpdate)
    {
        if (roomIds is not null) return roomIds;
        return forUpdate ? null : Array.Empty<int>();
    }

    /// <summary>
    /// Validate that every requested room id exists in the household (M1). Throws
    /// <see cref="ChoreValidationException"/> (→ 400 with a JSON body, M6) listing the missing ids.
    /// </summary>
    private static async Task EnsureRoomsExistAsync(ApplicationDbContext context, int householdId, IReadOnlyCollection<int> roomIds, CancellationToken cancellationToken)
    {
        if (roomIds.Count == 0) return;

        var distinct = roomIds.Distinct().ToList();
        var existing = await context.Rooms
            .Where(room => distinct.Contains(room.RoomId))
            .Select(room => room.RoomId)
            .ToListAsync(cancellationToken);

        var missing = distinct.Except(existing).ToList();
        if (missing.Count > 0)
        {
            throw new ChoreValidationException(
                $"Room(s) {string.Join(", ", missing)} do not exist in household {householdId}.");
        }
    }

    private static void ValidateName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ChoreValidationException("Chore name is required.");
        }
    }

    /// <summary>
    /// A Fixed/Flexible chore needs a cadence: a positive <c>IntervalDays</c> OR a non-empty
    /// <c>DaysOfWeek</c>. A <c>DayOfMonth</c>-only recurrence is rejected (D4-B — monthly-on-day deferred,
    /// E5 ceiling). OneOff has no cadence requirement.
    /// </summary>
    private const int MaxIntervalDays = 3650;

    private static void ValidateRecurrence(RecurrenceMode mode, int? intervalDays, ChoreDaysOfWeek? daysOfWeek, int? dayOfMonth)
    {
        if (mode == RecurrenceMode.OneOff)
        {
            return;
        }

        // A longer repeat can put the next due date past year 9999, and then the board cannot load for anyone.
        if (intervalDays > MaxIntervalDays)
        {
            throw new ChoreValidationException($"A chore can repeat every {MaxIntervalDays} days at most.");
        }

        var hasInterval = intervalDays is { } days && days > 0;
        var hasDaysOfWeek = daysOfWeek is { } dow && dow != ChoreDaysOfWeek.None;
        var hasDayOfMonth = dayOfMonth is { } dom && dom > 0;

        if (hasInterval || hasDaysOfWeek)
        {
            return;
        }

        if (hasDayOfMonth)
        {
            throw new ChoreValidationException(
                "Monthly-on-day recurrence (DayOfMonth) is not supported in v1 (D4-B). " +
                "Use a positive IntervalDays or a DaysOfWeek selection.");
        }

        throw new ChoreValidationException(
            $"A {mode} chore requires a positive IntervalDays or a DaysOfWeek selection.");
    }

    /// <summary>
    /// The multi-person requirement (D2): <c>1</c> = a normal single-completion chore (the default);
    /// <c>&gt;= 2</c> = co-sign. Reject <c>&lt; 1</c>. There is NO server-side upper bound (a member can leave;
    /// the create/edit UI caps the picker at the household member count, WP-06; an unsatisfiable count is
    /// recovered by editing it down, E1) — do not clamp.
    /// </summary>
    private static void ValidateRequiredCount(int requiredCount)
    {
        if (requiredCount < 1)
        {
            throw new ChoreValidationException("RequiredCount must be at least 1.");
        }
    }

    // Every versioned mutation saves through ConcurrencySave.SaveWithConcurrencyAsync (council C1: the client token is
    // set as the OriginalValue, so a stale token is a ConcurrencyConflictException → 409, never last-write-wins).
}
