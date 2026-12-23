<script lang="ts">
  import type { ChoreEquityDto, EquityWindow, CapacityTier } from '../types';
  import MemberAvatar from '#lib/shared/MemberAvatar.svelte';

  // ───────────────────────────────────────────────────────────────────────
  // Equity lens (the headline v1.1 view) — a NEUTRAL distribution of who has
  // carried the household's completion load over a window. NOT a leaderboard:
  // no ranking, no medals, no "winner/loser", no "behind" labels (M12/MN8).
  // It's a glanceable "how is the load spread", with a neutral equal-share
  // reference line so over/under the even split reads as information, not blame.
  //
  // ⚠ Contract: `sharePct` / `equalSharePct` are PERCENT 0..100 (WP-02). The bar
  //   width and the printed value use them DIRECTLY — NO client `* 100`.
  // ⚠ The falling-behind / up-for-grabs counts come STRAIGHT off the equity
  //   payload (WP-02 added them) — we never cross-reference the board DTO.
  // ⚠ All values are server-computed; this component does NO date math (MN9),
  //   no `new Date('YYYY-MM-DD')`, no dueness/decay recompute.
  //
  // The store owns the fetch + window switch + cache invalidation; this is a
  // pure render of `equity` plus loading/empty/error states. The week/all toggle
  // calls `onWindow`, which updates the store's `equityWindow` and triggers a
  // reload via App.svelte's $effect.
  // ───────────────────────────────────────────────────────────────────────

  interface Props {
    equity: ChoreEquityDto | null;
    window: EquityWindow;
    loading: boolean;
    error: string | null;
    /** Switch the reporting window (week/all). Reload happens via the App effect. */
    onWindow: (window: EquityWindow) => void;
    /** Retry after an error (re-runs loadEquity for the current window). */
    onRetry: () => void;
    /** Set the CURRENT user's own physical-capacity tier (self-only — MN5). */
    onCapacity: (tier: CapacityTier) => void;
    /** True while a capacity PATCH is in flight (disables the selector). */
    savingCapacity: boolean;
  }

  let { equity, window, loading, error, onWindow, onRetry, onCapacity, savingCapacity }: Props =
    $props();

  const WINDOWS: { id: EquityWindow; label: string }[] = [
    { id: 'week', label: 'This week' },
    { id: 'all', label: 'All time' },
  ];

  // ── Self-only capacity selector (Phase 15 WP-06, MN5/M6) ──────────────────
  // The current user sets ONLY their own physical-capacity tier. Descriptive,
  // never evaluative (M6): "Full" / "Reduced" / "Minimal" describe how much
  // physical work a member can take on right now — NOT a performance rating.
  // The selected tier reshapes each member's EXPECTED reference line (below);
  // it is NOT a target/quota or a blame label.
  const CAPACITY_TIERS: { id: CapacityTier; label: string }[] = [
    { id: 'Full', label: 'Full' },
    { id: 'Reduced', label: 'Reduced' },
    { id: 'Minimal', label: 'Minimal' },
  ];

  // The caller's current tier rides the equity payload (null ⇒ Full). No separate fetch (M7/P4).
  let callerTier = $derived<CapacityTier>(equity?.callerCapacityTier ?? 'Full');

  // Render a percent without trailing-zero noise (e.g. 25 → "25", 41.7 → "41.7").
  // Pure number formatting — NOT date math. Values already arrive as 0..100.
  function pct(value: number): string {
    return Number.isInteger(value) ? String(value) : value.toFixed(1);
  }

  // Show the strip only when there is a real multi-member distribution; a solo
  // household (or empty window) is noise as a distribution.
  let hasDistribution = $derived(
    equity != null && equity.members.length > 0 && equity.totalCompletions > 0,
  );

  // ── Planning footprint (Phase 15) ────────────────────────────────────────
  // The five planning lanes (chores set up / recipes / list items / hand-offs / meals planned)
  // are ALL-TIME, un-blended labeled tallies riding `equity.planning` (no new
  // fetch — M7). They show INDEPENDENTLY of the physical distribution gate above:
  // a low-physical, high-planning member (the founding case) must still surface,
  // so this section renders whenever there is ANY planning signal even if
  // `totalCompletions` is 0. NEVER sum the lanes, NEVER blend with points (MN4);
  // neutral framing only — no winner/loser, no ranking (M6). Order by display
  // name (stable, neutral — mirrors the physical rows).
  let planning = $derived(equity?.planning ?? []);

  let hasPlanningSignal = $derived(
    planning.some(
      (m) =>
        m.choresSetUp + m.recipesAdded + m.listItemsCurated + m.handOffs + m.mealsPlanned > 0,
    ),
  );

  let planningRows = $derived(
    [...planning].sort((a, b) => a.displayName.localeCompare(b.displayName)),
  );
</script>

<div class="ch-equity">
  <div class="ch-side">
    <header class="ch-equity-head">
      <h2 class="part-head">
        Chores done — {window === 'all' ? 'all time' : 'this week'}
        <small>How completed chores have been shared across the household.</small>
      </h2>
      <div class="choices" role="group" aria-label="Equity window">
        {#each WINDOWS as w (w.id)}
          <button
            type="button"
            aria-pressed={window === w.id}
            onclick={() => onWindow(w.id)}
          >
            {w.label}
          </button>
        {/each}
      </div>
    </header>

  {#if error}
    <div class="problem" role="alert">
      <span>{error}</span>
      <button type="button" class="b-text" onclick={onRetry}>Retry</button>
    </div>
  {:else if loading && equity == null}
    <p class="waiting">Loading the household load…</p>
  {:else if equity != null && hasDistribution}
    <section class="ch-equity-dist" aria-label="Per-member share of the load">
      <!-- Each row is a proportional bar at the member's actual share (`sharePct`).
           A neutral reference marker sits at THAT member's capacity-weighted EXPECTED
           share (`expectedSharePct`, Phase 15 WP-06) — so a Reduced/Minimal member's
           reference shifts to reflect their stated capacity, not a single flat line.
           Descriptive only — no ranking, no highlight of high/low (M6). Server values
           verbatim — NO client math (M7/MN9). -->
      <ul class="ch-equity-rows">
        {#each equity.members as member (member.userId)}
          <li class="ch-equity-row">
            <span class="ch-equity-who">
              <MemberAvatar
                name={member.displayName}
                initials={member.initials}
                pictureUrl={member.pictureUrl}
                size={28}
              />
              <span class="ch-equity-name">{member.displayName}</span>
            </span>
            <span class="ch-equity-track">
              <span
                class="ch-equity-bar"
                style="width: {member.sharePct}%;"
                aria-hidden="true"
              ></span>
              <span
                class="ch-equity-ref"
                style="left: {member.expectedSharePct}%;"
                aria-hidden="true"
              ></span>
            </span>
            <span class="ch-equity-figures">
              <span class="ch-equity-share">{pct(member.sharePct)}%</span>
              <span class="ch-equity-points">
                {member.points}
                {member.points === 1 ? 'pt' : 'pts'} · {member.completions} done
              </span>
            </span>
          </li>
        {/each}
      </ul>

      <p class="ch-equity-legend">
        <span class="ch-equity-legend-ref" aria-hidden="true"></span>
        The marker shows each person's expected share, adjusted for their stated capacity.
      </p>

      <!-- Outstanding work — discrete entries, distinct from the completed-effort
           bars above. "Up for grabs" = active chores nobody owns (AssignmentKind.None
           or a stale claim); "Falling behind" = active chores past due. These are
           household-level CHORE counts (never a per-person blame label, M12/MN8), and
           come straight off the equity payload (no board cross-reference). -->
      <div class="ch-equity-outstanding" aria-label="Outstanding work">
        <div class="ch-equity-stat" aria-label="{equity.upForGrabsCount} up for grabs">
          <span class="ch-equity-stat-count">{equity.upForGrabsCount}</span>
          <span class="ch-equity-stat-label">up for grabs</span>
        </div>
        <div class="ch-equity-stat" aria-label="{equity.fallingBehindCount} falling behind">
          <span class="ch-equity-stat-count">{equity.fallingBehindCount}</span>
          <span class="ch-equity-stat-label">falling behind</span>
        </div>
      </div>
    </section>
  {:else}
    <div class="nothing">
      <b>Nothing logged yet.</b>
      <p>No completions in this window — the load picture fills in as chores get done.</p>
    </div>
  {/if}

  </div>

  <div class="ch-side">
    <!-- Self-only physical-capacity selector (Phase 15 WP-06). The current user sets ONLY their own tier
         (MN5). Descriptive, not evaluative (M6): it reshapes that member's EXPECTED reference line below —
         it is never a score, target, or blame label. -->
    <div class="ch-cap">
      <h2 class="part-head" id="ch-cap-label">My physical capacity <small>Adjusts your share on the chart and filters heavier chores in 'Fits me'.</small></h2>
      <div class="choices" role="group" aria-labelledby="ch-cap-label">
        {#each CAPACITY_TIERS as tier (tier.id)}
          <button
            type="button"
            aria-pressed={callerTier === tier.id}
            disabled={savingCapacity}
            onclick={() => onCapacity(tier.id)}
          >
            {tier.label}
          </button>
        {/each}
      </div>
    </div>

  <!-- ── Planning footprint (Phase 15) ─────────────────────────────────────
       All-time system-building & coordination labor, as neutral labeled
       tallies per member. Gated on its OWN `hasPlanningSignal` — independent of
       the physical distribution above — so a low-physical, high-planning member
       still shows even when this window has zero completions. NO summed total,
       NO blended score (MN4); descriptive only, ordered by name (M6). Rides
       `equity.planning` — no new fetch (M7). -->
  {#if equity != null && hasPlanningSignal}
    <section class="ch-plan" aria-label="Planning and setup, all time">
      <h2 class="part-head">Planning &amp; setup — all time <small>Recipes, shopping lists, meal plans, and chore setup.</small></h2>
      <table>
        <thead>
          <tr>
            <td></td>
            <th scope="col">chores set up</th>
            <th scope="col">recipes</th>
            <th scope="col">list items</th>
            <th scope="col">hand-offs</th>
            <th scope="col">meals planned</th>
          </tr>
        </thead>
        <tbody>
          {#each planningRows as member (member.userId)}
            <tr>
              <th scope="row">{member.displayName}</th>
              <td>{member.choresSetUp}</td>
              <td>{member.recipesAdded}</td>
              <td>{member.listItemsCurated}</td>
              <td>{member.handOffs}</td>
              <td>{member.mealsPlanned}</td>
            </tr>
          {/each}
        </tbody>
      </table>
    </section>
  {/if}
  </div>
</div>

<style>
  .ch-equity {
    display: grid;
    gap: 28px;
    padding-top: 16px;
  }
  .ch-side {
    display: grid;
    gap: 28px;
    align-content: start;
    min-width: 0;
  }
  .choices {
    margin-top: 12px;
  }
  .choices button:disabled {
    opacity: 0.7;
    cursor: default;
  }
  .ch-equity-head + * {
    margin-top: -12px;
  }

  /* Each person's bar, with a mark at the share expected of them. No ranking and no good or bad colour. */
  .ch-equity-dist {
    display: grid;
    gap: 16px;
  }
  .ch-equity-rows {
    display: grid;
    gap: 14px;
    list-style: none;
    margin: 0;
    padding: 0;
  }
  .ch-equity-row {
    display: grid;
    grid-template-columns: minmax(120px, 1fr) minmax(0, 2.4fr) 152px;
    align-items: center;
    gap: 12px;
  }
  .ch-equity-who {
    display: flex;
    align-items: center;
    gap: 10px;
    min-width: 0;
  }
  .ch-equity-name {
    min-width: 0;
    font-size: 1.0625rem;
    font-weight: 500;
    line-height: 1.25;
    overflow-wrap: anywhere;
  }
  .ch-equity-track {
    position: relative;
    height: 18px;
    background: var(--recess);
  }
  .ch-equity-bar {
    position: absolute;
    inset: 0 auto 0 0;
    background: var(--tally);
    transition: width var(--glide);
  }
  .ch-equity-ref {
    position: absolute;
    inset: -4px auto -4px 0;
    width: 2px;
    background: var(--text);
    transform: translateX(-1px);
  }
  .ch-equity-figures {
    display: flex;
    align-items: baseline;
    justify-content: flex-end;
    flex-wrap: wrap;
    gap: 0 8px;
    font-variant-numeric: tabular-nums;
    text-align: right;
  }
  .ch-equity-share {
    font-size: 1.0625rem;
    font-weight: 650;
  }
  .ch-equity-points {
    color: var(--text-soft);
    font-size: 0.9375rem;
    white-space: nowrap;
  }
  .ch-equity-legend {
    display: flex;
    align-items: center;
    gap: 10px;
    margin: 0;
    color: var(--text-soft);
    font-size: 0.9375rem;
    line-height: 1.4;
  }
  .ch-equity-legend-ref {
    flex: none;
    width: 2px;
    height: 18px;
    background: var(--text);
  }
  .ch-equity-outstanding {
    display: flex;
    gap: 3px;
  }
  .ch-equity-stat {
    display: grid;
    flex: 1;
    gap: 3px;
    padding: 14px 16px 12px;
    background: var(--paper);
  }
  .ch-equity-stat-count {
    font: 650 1.75rem/1 var(--dish);
  }
  .ch-equity-stat-label {
    color: var(--text-soft);
  }

  table {
    width: 100%;
    border-collapse: collapse;
    font-variant-numeric: tabular-nums;
  }
  thead th {
    padding: 10px 0 8px 10px;
    color: var(--text-soft);
    font: 500 0.875rem/1.2 var(--ui);
    text-align: right;
    vertical-align: bottom;
  }
  tbody th {
    padding: 0;
    font: 500 1.0625rem/1.25 var(--ui);
    text-align: left;
    overflow-wrap: anywhere;
  }
  tbody td {
    height: 46px;
    padding: 0;
    font-size: 1.0625rem;
    text-align: right;
  }
  tbody tr {
    border-top: 1px solid var(--line);
  }

  @media (min-width: 1100px) {
    .ch-equity {
      grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
      gap: 32px;
    }
  }
  @media (max-width: 559.98px) {
    .ch-equity-row {
      grid-template-columns: 1fr auto;
      gap: 6px 12px;
    }
    .ch-equity-track {
      grid-column: 1 / -1;
      grid-row: 2;
    }
    thead th {
      padding-left: 8px;
      font-size: 0.8125rem;
    }
  }
</style>
