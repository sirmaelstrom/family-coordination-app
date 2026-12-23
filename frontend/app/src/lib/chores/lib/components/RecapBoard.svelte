<script lang="ts">
  import type { ChoreRecapDto } from '../types';

  // ───────────────────────────────────────────────────────────────────────
  // Recap lens — the in-app view of the weekly recap. Two parts:
  //   1. THIS WEEK — the SAME content the Discord digest posts (collective
  //      headline, per-member effort split, "needs attention" chores, "up for
  //      grabs" count). So the app and the channel never tell a different story.
  //   2. WEEK OVER WEEK — a column chart of completions per week (the trend the
  //      digest can't show), current week highlighted as the partial last bar.
  //
  // ⚠ Framing (mirrors the digest, M12/MN8): collective + non-punitive. The
  //   distribution is neutral (alphabetical, no ranking); "needs attention" names
  //   CHORES, not people. No leaderboard.
  // ⚠ MN9 — NO client date math. `weekStartLocal` is a "YYYY-MM-DD" string already
  //   resolved in the household timezone server-side; we format it by SPLITTING the
  //   parts (never `new Date('YYYY-MM-DD')`, which would shift the day in US zones).
  // ⚠ All values are server-computed; this is a pure render plus loading/empty/error.
  //   The store owns the fetch + cache invalidation.
  // ───────────────────────────────────────────────────────────────────────

  interface Props {
    recap: ChoreRecapDto | null;
    loading: boolean;
    error: string | null;
    /** Retry after an error (re-runs loadRecap). */
    onRetry: () => void;
  }

  let { recap, loading, error, onRetry }: Props = $props();

  const MONTHS = [
    'Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun',
    'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec',
  ];

  /**
   * Format a "YYYY-MM-DD" week-start as a short "Mon D" label. MN9-safe: we parse
   * the parts ourselves and NEVER construct a Date from a date-only string.
   */
  function weekLabel(iso: string): string {
    const parts = iso.split('-');
    const m = Number.parseInt(parts[1] ?? '', 10);
    const d = Number.parseInt(parts[2] ?? '', 10);
    if (!m || !d || m < 1 || m > 12) return iso;
    return `${MONTHS[m - 1]} ${d}`;
  }

  /** Percent without trailing-zero noise (25 → "25", 41.7 → "41.7"). Values arrive 0..100. */
  function pct(value: number): string {
    return Number.isInteger(value) ? String(value) : value.toFixed(1);
  }

  let current = $derived(recap?.current ?? null);
  let trend = $derived(recap?.trend ?? []);

  // Show the per-member split only when there's a real multi-member week.
  let hasDistribution = $derived(
    current != null && current.distribution.length > 0 && current.totalCompletions > 0,
  );

  // Column-chart scaling: tallest bar = the busiest week (min 1 to avoid /0).
  let maxCompletions = $derived(
    Math.max(1, ...trend.map((t) => t.totalCompletions)),
  );

  // Only worth drawing the trend if there's more than the current (partial) week,
  // or any past activity to compare against.
  let hasTrend = $derived(trend.length > 1);

  // ── Phase 15 (logbook) additions ────────────────────────────────────────
  //
  // ⚠ MN2/E1 (load-bearing): the per-week distribution is a WITHIN-week breakdown
  //   on ONE selected week — NEVER a single member's value drawn as a line across
  //   weeks (that rebuilds the dropped "B" scoreboard). The week selection is
  //   COMPONENT-LOCAL state (not the store); it defaults to the current week.

  /** The selected week's `weekStartLocal`, or null ⇒ fall back to the current/latest week. */
  let selectedWeek = $state<string | null>(null);

  let selectedWeekLocal = $derived(
    selectedWeek ??
      trend.find((t) => t.isCurrent)?.weekStartLocal ??
      trend.at(-1)?.weekStartLocal ??
      null,
  );
  let selectedPoint = $derived(
    trend.find((t) => t.weekStartLocal === selectedWeekLocal) ?? null,
  );

  function selectWeek(weekStartLocal: string): void {
    selectedWeek = weekStartLocal;
  }

  let milestones = $derived(recap?.milestones ?? null);
  let keptMoments = $derived(recap?.keptMoments ?? []);
  let whatGotTended = $derived(recap?.whatGotTended ?? []);
  let goneQuiet = $derived(recap?.goneQuiet ?? []);

  // What-got-tended bar scaling (min 1 to avoid /0).
  let maxTended = $derived(Math.max(1, ...whatGotTended.map((t) => t.completions)));
</script>

<div class="ch-recap">
  {#if error}
    <div class="problem" role="alert">
      <span>{error}</span>
      <button type="button" class="b-text" onclick={onRetry}>Retry</button>
    </div>
  {:else if loading && recap == null}
    <p class="waiting">Loading the recap…</p>
  {:else if current != null}
    <!-- ── This week ─────────────────────────────────────────────────────── -->
    <section class="ch-recap-current" aria-label="This week's recap">
      <h2 class="ch-recap-headline"><small>Week of {weekLabel(current.weekStartLocal)}</small> {current.headline}</h2>

      <div class="ch-recap-totals">
        <div class="ch-recap-total">
          <span class="ch-recap-total-num">{current.totalCompletions}</span>
          <span class="ch-recap-total-label">
            {current.totalCompletions === 1 ? 'chore done' : 'chores done'}
          </span>
        </div>
        <div class="ch-recap-total">
          <span class="ch-recap-total-num">{current.totalPoints}</span>
          <span class="ch-recap-total-label">
            {current.totalPoints === 1 ? 'point' : 'points'}
          </span>
        </div>
        <div class="ch-recap-total">
          <span class="ch-recap-total-num">{current.upForGrabsCount}</span>
          <span class="ch-recap-total-label">up for grabs</span>
        </div>
      </div>

      {#if hasDistribution}
        <!-- Per-member effort split — neutral (alphabetical, no ranking). Bar width
             is the member's actual share (`sharePct`, percent 0..100 — used directly). -->
        <ul class="ch-recap-rows" aria-label="This week's effort by person">
          {#each current.distribution as member, i (i)}
            <li class="ch-recap-row">
              <span class="ch-recap-name">{member.displayName}</span>
              <span class="ch-recap-track">
                <span
                  class="ch-recap-bar"
                  style="width: {member.sharePct}%;"
                  aria-hidden="true"
                ></span>
              </span>
              <span class="ch-recap-figures">
                <span class="ch-recap-share">{pct(member.sharePct)}%</span>
                <span class="ch-recap-points">
                  {member.points}
                  {member.points === 1 ? 'pt' : 'pts'}
                </span>
              </span>
            </li>
          {/each}
        </ul>
      {:else}
        <p class="ch-recap-empty-week">Nothing logged this week yet — it fills in as chores get done.</p>
      {/if}

      {#if current.fallingBehind.length > 0}
        <!-- Needs attention — names CHORES, not people (M12/MN8). Same list the digest sends. -->
        <div class="ch-recap-attention">
          <span class="ch-recap-attention-label">Needs attention</span>
          <ul class="ch-recap-chips">
            {#each current.fallingBehind as name, i (i)}
              <li class="ch-recap-chip">{name}</li>
            {/each}
          </ul>
        </div>
      {/if}
    </section>

    <!-- ── Week over week ────────────────────────────────────────────────── -->
    {#if hasTrend}
      <section class="ch-recap-trend" aria-label="Chores completed each week">
        <h2 class="part-head">Week over week <small>Chores completed each week — this week is the last bar.</small></h2>
        <ol class="ch-recap-chart">
          {#each trend as week (week.weekStartLocal)}
            <li class="ch-recap-col" class:is-current={week.isCurrent} class:is-selected={week.weekStartLocal === selectedWeekLocal}>
              <!-- The column doubles as the week selector for the breakdown below (Phase 15). A real
                   <button> keeps click + keyboard (Enter/Space) native and accessible. -->
              <button
                type="button"
                class="ch-recap-col-btn"
                aria-pressed={week.weekStartLocal === selectedWeekLocal}
                aria-label="Show {week.isCurrent ? 'this week' : weekLabel(week.weekStartLocal)}'s breakdown"
                onclick={() => selectWeek(week.weekStartLocal)}
              >
                <span class="ch-recap-col-num">{week.totalCompletions}</span>
                <span class="ch-recap-col-track" aria-hidden="true">
                  <span
                    class="ch-recap-col-bar"
                    style="height: {(week.totalCompletions / maxCompletions) * 100}%;"
                  ></span>
                </span>
                <span class="ch-recap-col-label">
                  {week.isCurrent ? 'This week' : weekLabel(week.weekStartLocal)}
                </span>
              </button>
            </li>
          {/each}
        </ol>
      </section>
    {/if}

    <!-- ══ Phase 15 logbook sections (APPENDED — the sections above are unchanged) ══ -->

    <!-- ── Per-week breakdown (a WITHIN-week split on the selected week — never a
            per-person line across weeks, MN2/E1) ──────────────────────────── -->
    {#if hasTrend && selectedPoint != null}
      <section class="ch-recap-breakdown" aria-label="Breakdown for the selected week">
        <h2 class="part-head">Who tended what <small>{selectedPoint.isCurrent ? 'This week' : `Week of ${weekLabel(selectedPoint.weekStartLocal)}`} —
            tap a bar above to look back.</small></h2>
        {#if selectedPoint.distribution.length > 0 && selectedPoint.totalPoints > 0}
          <ul class="ch-recap-rows" aria-label="Effort by person for the selected week">
            {#each selectedPoint.distribution as member, i (i)}
              <li class="ch-recap-row">
                <span class="ch-recap-name">{member.displayName}</span>
                <span class="ch-recap-track">
                  <span class="ch-recap-bar" style="width: {member.sharePct}%;" aria-hidden="true"></span>
                </span>
                <span class="ch-recap-figures">
                  <span class="ch-recap-share">{pct(member.sharePct)}%</span>
                  <span class="ch-recap-points">{member.points} {member.points === 1 ? 'pt' : 'pts'}</span>
                </span>
              </li>
            {/each}
          </ul>
        {:else}
          <p class="ch-recap-empty-week">No completions this week — a quiet stretch.</p>
        {/if}
      </section>
    {/if}

    <!-- ── Milestones (collective — effort/count facts, no ranking) ────────── -->
    {#if milestones != null && (milestones.bestWeek != null || milestones.seasonTotalCompletions > 0 || milestones.firstEvers.length > 0)}
      <section class="ch-recap-milestones" aria-label="Milestones">
        <h2 class="part-head">Milestones</h2>
        <div class="ch-recap-totals">
          <div class="ch-recap-total">
            <span class="ch-recap-total-num">{milestones.seasonTotalCompletions}</span>
            <span class="ch-recap-total-label">chores this season</span>
          </div>
          <div class="ch-recap-total">
            <span class="ch-recap-total-num">{milestones.seasonTotalPoints}</span>
            <span class="ch-recap-total-label">points this season</span>
          </div>
          <div class="ch-recap-total">
            <span class="ch-recap-total-num">{milestones.longestActiveStreakWeeks}</span>
            <span class="ch-recap-total-label">
              {milestones.longestActiveStreakWeeks === 1 ? 'week streak' : 'weeks streak'}
            </span>
          </div>
          {#if milestones.bestWeek != null}
            <div class="ch-recap-total">
              <span class="ch-recap-total-num">{milestones.bestWeek.totalCompletions}</span>
              <span class="ch-recap-total-label">best week ({weekLabel(milestones.bestWeek.weekStartLocal)})</span>
            </div>
          {/if}
        </div>
        {#if milestones.firstEvers.length > 0}
          <div class="ch-recap-firsts">
            <span class="ch-recap-firsts-label">First time this season</span>
            <ul class="ch-recap-chips">
              {#each milestones.firstEvers as first, i (i)}
                <li class="ch-recap-chip solid">{first.choreName}</li>
              {/each}
            </ul>
          </div>
        {/if}
      </section>
    {/if}

    <!-- ── Kept moments (notes & photos — the pride-forward highlights) ────── -->
    {#if keptMoments.length > 0}
      <section class="ch-recap-moments" aria-label="Kept moments">
        <h2 class="part-head">Kept moments</h2>
        <ul class="ch-recap-moment-list">
          {#each keptMoments as moment, i (i)}
            <li class="ch-recap-moment">
              <span class="ch-recap-moment-chore">{moment.choreName}</span>
              <span class="ch-recap-moment-date">{weekLabel(moment.localDate)}</span>
              {#if moment.hasPhoto}<span class="ch-recap-moment-photo" title="has a photo">📷</span>{/if}
              {#if moment.note}<p class="ch-recap-moment-note">{moment.note}</p>{/if}
            </li>
          {/each}
        </ul>
      </section>
    {/if}

    <!-- ── What got tended (per-room — roomless bucketed as "General") ─────── -->
    {#if whatGotTended.length > 0}
      <section class="ch-recap-tended" aria-label="What got tended">
        <h2 class="part-head">What got tended</h2>
        <ul class="ch-recap-tended-list">
          {#each whatGotTended as room, i (i)}
            <li class="ch-recap-tended-row">
              <span class="ch-recap-name">{room.roomName}</span>
              <span class="ch-recap-track">
                <span
                  class="ch-recap-bar"
                  style="width: {(room.completions / maxTended) * 100}%;"
                  aria-hidden="true"
                ></span>
              </span>
              <span class="ch-recap-points">{room.completions}</span>
            </li>
          {/each}
        </ul>
      </section>
    {/if}

    <!-- ── Quiet corners (the shared gone-quiet band — framed collectively) ── -->
    {#if goneQuiet.length > 0}
      <section class="ch-recap-quiet" aria-label="Quiet corners">
        <h2 class="part-head">Quiet corners <small>Chores that haven't been done in a while.</small></h2>
        <ul class="ch-recap-moment-list">
          {#each goneQuiet as q, i (i)}
            <li class="ch-recap-moment">
              <span class="ch-recap-moment-chore">{q.choreName}</span>
              <span class="ch-recap-moment-date">{q.reason === 'snoozed' ? 'Snoozed' : 'Missed'}</span>
              <p class="ch-recap-moment-note">
                {q.cadenceLabel},
                {#if q.lastCompletedLocalDate}
                  last done {weekLabel(q.lastCompletedLocalDate)}
                {:else}
                  never done yet
                {/if}
              </p>
            </li>
          {/each}
        </ul>
      </section>
    {/if}
  {:else}
    <div class="nothing">
      <b>No recap yet.</b>
      <p>The weekly recap fills in as chores get completed.</p>
    </div>
  {/if}
</div>

<style>
  .ch-recap {
    display: grid;
    gap: 28px;
  }
  .ch-recap > section {
    display: grid;
    gap: 14px;
    align-content: start;
    min-width: 0;
  }
  .ch-recap-headline {
    display: grid;
    gap: 4px;
    margin: 0;
    font-size: 1.625rem;
    letter-spacing: -0.018em;
    line-height: 1.15;
  }
  .ch-recap-headline small {
    color: var(--text-soft);
    font: 500 0.9375rem/1.2 var(--ui);
    letter-spacing: 0;
  }
  .ch-recap-totals {
    display: flex;
    flex-wrap: wrap;
    gap: 3px;
  }
  .ch-recap-total {
    display: grid;
    flex: 1 1 100px;
    gap: 4px;
    align-content: start;
    padding: 14px 16px 12px;
    background: var(--paper);
  }
  .ch-recap-total-num {
    font: 650 1.75rem/1 var(--dish);
  }
  .ch-recap-total-label {
    color: var(--text-soft);
    line-height: 1.25;
  }

  .ch-recap-rows,
  .ch-recap-tended-list,
  .ch-recap-moment-list,
  .ch-recap-chips,
  .ch-recap-chart {
    list-style: none;
    margin: 0;
    padding: 0;
  }
  .ch-recap-rows,
  .ch-recap-tended-list {
    display: grid;
    gap: 12px;
  }
  .ch-recap-row,
  .ch-recap-tended-row {
    display: grid;
    grid-template-columns: minmax(96px, 1fr) minmax(0, 2.4fr) 96px;
    align-items: center;
    gap: 12px;
  }
  .ch-recap-tended-row {
    grid-template-columns: minmax(96px, 1fr) minmax(0, 2.4fr) 28px;
  }
  .ch-recap-name {
    min-width: 0;
    font-size: 1.0625rem;
    font-weight: 500;
    line-height: 1.25;
    overflow-wrap: anywhere;
  }
  .ch-recap-track {
    position: relative;
    height: 18px;
    background: var(--recess);
  }
  .ch-recap-bar {
    position: absolute;
    inset: 0 auto 0 0;
    background: var(--tally);
    transition: width var(--glide);
  }
  .ch-recap-figures {
    display: flex;
    align-items: baseline;
    justify-content: flex-end;
    gap: 8px;
    font-variant-numeric: tabular-nums;
  }
  .ch-recap-share {
    font-size: 1.0625rem;
    font-weight: 650;
  }
  .ch-recap-points {
    color: var(--text-soft);
    font-size: 0.9375rem;
    text-align: right;
    white-space: nowrap;
  }
  .ch-recap-empty-week {
    margin: 0;
    color: var(--text-soft);
    line-height: 1.45;
  }
  .ch-recap-attention,
  .ch-recap-firsts {
    display: grid;
    gap: 8px;
  }
  .ch-recap-attention-label,
  .ch-recap-firsts-label {
    font-size: 1.0625rem;
    font-weight: 650;
  }
  .ch-recap-chips {
    display: flex;
    flex-wrap: wrap;
    gap: 3px;
  }
  .ch-recap-chip {
    padding: 9px 14px;
    background: var(--paper);
    line-height: 1.25;
  }

  .ch-recap-chart {
    display: flex;
    align-items: flex-end;
    gap: 3px;
  }
  .ch-recap-col {
    flex: 1 1 0;
    min-width: 0;
  }
  .ch-recap-col-btn {
    display: grid;
    justify-items: center;
    gap: 6px;
    width: 100%;
    padding: 8px 0;
    border: 0;
    background: var(--paper);
    color: var(--text-soft);
    font: inherit;
    cursor: pointer;
  }
  .ch-recap-col-num {
    font-variant-numeric: tabular-nums;
  }
  .ch-recap-col-track {
    display: flex;
    align-items: flex-end;
    justify-content: center;
    width: 100%;
    height: 96px;
  }
  .ch-recap-col-bar {
    width: 60%;
    max-width: 36px;
    min-height: 3px;
    background: var(--tally);
    transition: height var(--glide);
  }
  .ch-recap-col-label {
    max-width: 100%;
    font-size: 0.8125rem;
    line-height: 1.2;
    text-align: center;
  }
  @media (hover: hover) {
    .ch-recap-col-btn:hover {
      background: var(--recess);
    }
  }
  .ch-recap-col.is-selected .ch-recap-col-btn {
    background: var(--now);
    color: var(--on-now);
    font-weight: 600;
  }
  .ch-recap-col.is-selected .ch-recap-col-bar {
    background: var(--on-now);
  }

  .ch-recap-moment-list {
    margin-top: -8px;
  }
  .ch-recap-moment {
    display: flex;
    flex-wrap: wrap;
    align-items: baseline;
    gap: 2px 10px;
    padding: 10px 0;
    line-height: 1.35;
  }
  .ch-recap-moment + .ch-recap-moment {
    border-top: 1px solid var(--line);
  }
  .ch-recap-moment-chore {
    font-size: 1.0625rem;
    font-weight: 500;
  }
  .ch-recap-moment-date {
    margin-left: auto;
    color: var(--text-soft);
    font-size: 0.9375rem;
  }
  .ch-recap-moment-photo {
    font-size: 0.875rem;
  }
  .ch-recap-moment-note {
    flex-basis: 100%;
    margin: 0;
    color: var(--text-soft);
  }

  @media (max-width: 559.98px) {
    .ch-recap-row {
      grid-template-columns: 1fr auto;
      gap: 6px 12px;
    }
    .ch-recap-row .ch-recap-track {
      grid-column: 1 / -1;
      grid-row: 2;
    }
  }
  @media (min-width: 960px) {
    .ch-recap:has(.ch-recap-current) {
      display: block;
      columns: 2;
      column-gap: 32px;
    }
    .ch-recap > section {
      break-inside: avoid;
      margin-bottom: 32px;
    }
    /* The bars and the week they pick stay in one column. */
    .ch-recap > .ch-recap-breakdown + section {
      break-before: column;
    }
  }
</style>
