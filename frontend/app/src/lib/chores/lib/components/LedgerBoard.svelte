<script lang="ts">
  import type { ChoreLedgerDto, LedgerEventDto, GhostDto } from '../types';

  // ───────────────────────────────────────────────────────────────────────
  // Ledger lens (C) — the browsable completion ledger. Three parts:
  //   1. THE WEAVE — a mosaic of weeks × weekdays; one stitch per finished
  //      chore, day by day. Thin days are thin, empty days are empty, and a
  //      missed expected beat renders as a hollow mark. Gaps show as gaps.
  //   2. GONE QUIET — chores that stopped appearing (≥2 trailing misses),
  //      framed as a question for the house, never a verdict on a person.
  //   3. THE RECORD — the completion feed, newest week first, grouped by day,
  //      with ghost rows (expected-but-missing beats) sitting alongside.
  //
  // ⚠ Framing (load-bearing — honest/pride-forward, NOT nagging): a gap belongs
  //   to the CHORE, never to a person. Ghosts read as gentle "this beat was
  //   missed (snoozed/slipped)". displayName only — no ranking, no scoreboard.
  // ⚠ MN9 — NO client date math on a date-only string. `localDate`/`weekStartLocal`
  //   are "YYYY-MM-DD" already resolved in the household tz server-side. We format
  //   by SPLITTING parts, and step days only via `Date.UTC(...)` on explicit numeric
  //   components (never `new Date('YYYY-MM-DD')`, which shifts the day in US zones).
  // ⚠ Pure render + loading/empty/error. The store owns fetch + cache invalidation.
  // ───────────────────────────────────────────────────────────────────────

  interface Props {
    ledger: ChoreLedgerDto | null;
    loading: boolean;
    error: string | null;
    /** Retry after an error (re-runs loadLedger). */
    onRetry: () => void;
  }

  let { ledger, loading, error, onRetry }: Props = $props();

  const MONTHS = [
    'Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun',
    'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec',
  ];
  const DOW = ['M', 'T', 'W', 'T', 'F', 'S', 'S'];
  const MAX_CELL_DOTS = 5;

  /** Format "YYYY-MM-DD" as "Mon D" (MN9-safe — split parts, never Date-parse a string). */
  function dayLabel(iso: string): string {
    const parts = iso.split('-');
    const m = Number.parseInt(parts[1] ?? '', 10);
    const d = Number.parseInt(parts[2] ?? '', 10);
    if (!m || !d || m < 1 || m > 12) return iso;
    return `${MONTHS[m - 1]} ${d}`;
  }

  /**
   * Step a "YYYY-MM-DD" date by `days`, MN9-safe. Uses `Date.UTC` on the EXPLICIT
   * numeric parts (not a string parse) so month/year rollover is correct and the
   * result never shifts across a timezone — the sanctioned escape from the date footgun.
   */
  function addDaysIso(iso: string, days: number): string {
    const parts = iso.split('-');
    const y = Number.parseInt(parts[0] ?? '', 10);
    const m = Number.parseInt(parts[1] ?? '', 10);
    const d = Number.parseInt(parts[2] ?? '', 10);
    const dt = new Date(Date.UTC(y, m - 1, d + days));
    const yy = dt.getUTCFullYear();
    const mm = String(dt.getUTCMonth() + 1).padStart(2, '0');
    const dd = String(dt.getUTCDate()).padStart(2, '0');
    return `${yy}-${mm}-${dd}`;
  }

  let events = $derived(ledger?.events ?? []);
  let weeks = $derived(ledger?.weeks ?? []);
  let ghosts = $derived(ledger?.ghosts ?? []);
  let goneQuiet = $derived(ledger?.goneQuiet ?? []);
  /** Server-stamped local "today" — the weave stops here; later cells are the unwritten future. */
  let today = $derived(ledger?.windowEndLocal ?? '');

  // Per-day indexes (grouped by the date STRING — never parsed). ISO dates sort lexicographically.
  let eventsByDate = $derived.by(() => {
    const map = new Map<string, LedgerEventDto[]>();
    for (const e of events) {
      const list = map.get(e.localDate);
      if (list) list.push(e);
      else map.set(e.localDate, [e]);
    }
    return map;
  });
  let ghostsByDate = $derived.by(() => {
    const map = new Map<string, GhostDto[]>();
    for (const g of ghosts) {
      const list = map.get(g.expectedLocalDate);
      if (list) list.push(g);
      else map.set(g.expectedLocalDate, [g]);
    }
    return map;
  });

  interface DayCell {
    date: string;
    count: number;
    hasGhost: boolean;
    isFuture: boolean;
    isToday: boolean;
  }
  interface WeaveWeek {
    weekStartLocal: string;
    completions: number;
    cells: DayCell[];
  }

  // The weave: one column per week (oldest→newest), each a Mon→Sun stack of day cells.
  let weaveWeeks = $derived.by((): WeaveWeek[] =>
    weeks.map((w) => ({
      weekStartLocal: w.weekStartLocal,
      completions: w.completions,
      cells: Array.from({ length: 7 }, (_, i): DayCell => {
        const date = addDaysIso(w.weekStartLocal, i);
        return {
          date,
          count: eventsByDate.get(date)?.length ?? 0,
          hasGhost: ghostsByDate.has(date),
          isFuture: today !== '' && date > today,
          isToday: date === today,
        };
      }),
    })),
  );

  interface FeedDay {
    date: string;
    events: LedgerEventDto[];
    ghosts: GhostDto[];
  }
  interface FeedWeek {
    weekStartLocal: string;
    completions: number;
    days: FeedDay[];
  }

  // The record feed: newest week first; within each, only days that carry an event or a ghost, newest first.
  let feedWeeks = $derived.by((): FeedWeek[] => {
    const out: FeedWeek[] = [];
    for (let i = weeks.length - 1; i >= 0; i--) {
      const w = weeks[i];
      const days: FeedDay[] = [];
      for (let r = 6; r >= 0; r--) {
        const date = addDaysIso(w.weekStartLocal, r);
        if (today !== '' && date > today) continue; // the unwritten future
        const dayEvents = eventsByDate.get(date) ?? [];
        const dayGhosts = ghostsByDate.get(date) ?? [];
        if (dayEvents.length === 0 && dayGhosts.length === 0) continue;
        days.push({ date, events: dayEvents, ghosts: dayGhosts });
      }
      if (days.length > 0) out.push({ weekStartLocal: w.weekStartLocal, completions: w.completions, days });
    }
    return out;
  });

  let totalEntries = $derived(events.length);
  let hasAnyRecord = $derived(events.length > 0 || ghosts.length > 0 || goneQuiet.length > 0);
</script>

<div class="ch-ledger">
  {#if error}
    <div class="problem" role="alert">
      <span>{error}</span>
      <button type="button" class="b-text" onclick={onRetry}>Retry</button>
    </div>
  {:else if loading && ledger == null}
    <p class="waiting">Loading history…</p>
  {:else if ledger != null && hasAnyRecord}
    <!-- ── Masthead ─────────────────────────────────────────────────────── -->
    <header class="ch-ledger-masthead">
      <b>{totalEntries}</b>
      <p>
        <span>{totalEntries === 1 ? 'chore done' : 'chores done'}</span>
        Completed chores from {dayLabel(ledger.windowStartLocal)} through today.
      </p>
    </header>

    <!-- ── Activity ─────────────────────────────────────────────────────── -->
    {#if weaveWeeks.length > 0}
      <section class="ch-ledger-weave-wrap" aria-label="Activity — completed chores by day">
        <h2 class="part-head">Activity <small>One dot per completed chore; dashed boxes were missed.</small></h2>
        <div class="ch-ledger-weave">
          <div class="ch-ledger-dow" aria-hidden="true">
            {#each DOW as label, i (i)}<span>{label}</span>{/each}
          </div>
          {#each weaveWeeks as week (week.weekStartLocal)}
            <div
              class="ch-ledger-wk"
              title="Week of {dayLabel(week.weekStartLocal)} — {week.completions} {week.completions === 1
                ? 'entry'
                : 'entries'}"
            >
              {#each week.cells as cell (cell.date)}
                <span
                  class="ch-ledger-cell"
                  class:future={cell.isFuture}
                  class:empty={!cell.isFuture && cell.count === 0 && !cell.hasGhost}
                  class:missed={!cell.isFuture && cell.count === 0 && cell.hasGhost}
                  class:today={cell.isToday}
                  aria-hidden="true"
                >
                  {#if cell.count > 0}
                    {#each Array.from({ length: Math.min(cell.count, MAX_CELL_DOTS) }) as _, i (i)}<i></i>{/each}
                  {/if}
                </span>
              {/each}
            </div>
          {/each}
        </div>
      </section>
    {/if}

    <!-- ── Missed recently ──────────────────────────────────────────────── -->
    {#if goneQuiet.length > 0}
      <section class="ch-ledger-quiet" aria-label="Missed recently">
        <h2 class="part-head">Missed recently <small>Chores that haven't been done in a while.</small></h2>
        <ul class="ch-ledger-quiet-list">
          {#each goneQuiet as q, i (i)}
            <li class="ch-ledger-entry">
              <span class="ch-ledger-chore">{q.choreName}</span>
              <span class="ch-ledger-pts">{q.reason === 'snoozed' ? 'Snoozed' : 'Missed'}</span>
              <p class="ch-ledger-note">
                {q.cadenceLabel},
                {#if q.lastCompletedLocalDate}
                  last done {dayLabel(q.lastCompletedLocalDate)}
                {:else}
                  never done yet
                {/if}
              </p>
            </li>
          {/each}
        </ul>
      </section>
    {/if}

    <!-- ── History (feed) ───────────────────────────────────────────────── -->
    {#if feedWeeks.length > 0}
      <section class="ch-ledger-record" aria-label="History — newest first">
        <h2 class="part-head">History</h2>
        {#each feedWeeks as week (week.weekStartLocal)}
          <div class="ch-ledger-wksep">
            <span class="ch-ledger-wl">Week of {dayLabel(week.weekStartLocal)}</span>
            <span class="ch-ledger-wc">
              {week.completions} {week.completions === 1 ? 'entry' : 'entries'}
            </span>
          </div>
          {#each week.days as day (day.date)}
            <div class="ch-ledger-day">
              <div class="ch-ledger-dayh" class:is-today={day.date === today}>
                <span class="ch-ledger-dl">{day.date === today ? 'Today' : dayLabel(day.date)}</span>
              </div>
              {#each day.events as event, i (i)}
                <div class="ch-ledger-entry">
                  <span class="ch-ledger-chore">{event.choreName}</span>
                  <span class="ch-ledger-who">{event.doerDisplayName}</span>
                  <span class="ch-ledger-pts">{event.points} {event.points === 1 ? 'pt' : 'pts'}</span>
                  {#if event.hasPhoto}<span class="ch-ledger-photo" title="has a photo">📷</span>{/if}
                  {#if event.note}<p class="ch-ledger-note">{event.note}</p>{/if}
                </div>
              {/each}
              {#each day.ghosts as ghost, i (i)}
                <div class="ch-ledger-entry ch-ledger-ghost">
                  <span class="ch-ledger-chore">{ghost.choreName}</span>
                  <span class="ch-ledger-pts">{ghost.reason === 'snoozed' ? 'Snoozed' : 'Missed'}</span>
                </div>
              {/each}
            </div>
          {/each}
        {/each}
      </section>
    {/if}
  {:else}
    <div class="nothing">
      <b>No history yet.</b>
      <p>Completed chores will appear here as they get done.</p>
    </div>
  {/if}
</div>

<style>
  .ch-ledger {
    display: grid;
    gap: 28px;
  }
  .ch-ledger-masthead {
    display: flex;
    align-items: center;
    gap: 16px;
  }
  .ch-ledger-masthead b {
    font: 650 3.25rem/1 var(--dish);
    letter-spacing: -0.03em;
  }
  .ch-ledger-masthead p {
    margin: 0;
    color: var(--text-soft);
    line-height: 1.35;
  }
  .ch-ledger-masthead span {
    display: block;
    color: var(--text);
    font-size: 1.125rem;
    font-weight: 600;
  }

  /* Weeks across, weekdays down. A dot for each chore done; an outline where one was missed. */
  .ch-ledger-weave {
    display: flex;
    gap: 3px;
    margin-top: 14px;
  }
  .ch-ledger-dow,
  .ch-ledger-wk {
    display: grid;
    gap: 3px;
  }
  .ch-ledger-dow {
    padding-right: 6px;
  }
  .ch-ledger-dow span {
    height: 24px;
    color: var(--text-soft);
    font-size: 0.875rem;
    line-height: 24px;
  }
  .ch-ledger-wk {
    flex: 1;
    min-width: 0;
  }
  .ch-ledger-cell {
    display: flex;
    flex-wrap: wrap;
    align-content: center;
    justify-content: center;
    gap: 2px;
    height: 24px;
    background: var(--recess);
  }
  .ch-ledger-cell.empty {
    background: var(--paper);
  }
  .ch-ledger-cell.future {
    visibility: hidden;
  }
  .ch-ledger-cell.missed {
    background: none;
    border: 1px dashed var(--color-line-strong);
  }
  .ch-ledger-cell.today {
    outline: 2px solid var(--text);
    outline-offset: 1px;
  }
  .ch-ledger-cell i {
    width: 6px;
    height: 6px;
    border-radius: 50%;
    background: var(--tally);
  }

  .ch-ledger-quiet-list {
    list-style: none;
    margin: 0;
    padding: 0;
  }
  .ch-ledger-wksep {
    display: flex;
    align-items: baseline;
    justify-content: space-between;
    gap: 8px;
    padding: 14px 0 0;
    font-size: 1.0625rem;
    font-weight: 650;
  }
  .ch-ledger-wksep:not(.part-head + *) {
    margin-top: 14px;
    border-top: 2px solid var(--line);
  }
  .ch-ledger-wc,
  .ch-ledger-dl {
    color: var(--text-soft);
    font-size: 0.9375rem;
    font-weight: 500;
  }
  .ch-ledger-dayh {
    padding: 12px 0 2px;
  }
  .ch-ledger-dayh.is-today .ch-ledger-dl {
    color: var(--text);
    font-weight: 650;
  }
  .ch-ledger-entry {
    display: flex;
    flex-wrap: wrap;
    align-items: baseline;
    gap: 2px 10px;
    padding: 9px 0;
    line-height: 1.3;
  }
  .ch-ledger-entry + .ch-ledger-entry {
    border-top: 1px solid var(--line);
  }
  .ch-ledger-chore {
    min-width: 0;
    font-size: 1.0625rem;
    font-weight: 500;
    overflow-wrap: anywhere;
  }
  .ch-ledger-who,
  .ch-ledger-pts {
    color: var(--text-soft);
    font-size: 0.9375rem;
  }
  .ch-ledger-pts {
    margin-left: auto;
    font-variant-numeric: tabular-nums;
  }
  .ch-ledger-photo {
    font-size: 0.875rem;
  }
  .ch-ledger-note {
    flex-basis: 100%;
    margin: 0;
    color: var(--text-soft);
  }
  .ch-ledger-ghost .ch-ledger-chore {
    color: var(--text-soft);
  }

  @media (min-width: 960px) {
    .ch-ledger {
      grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
      align-items: start;
      gap: 28px 32px;
    }
    .ch-ledger > * {
      grid-column: 1;
    }
    .ch-ledger > .ch-ledger-record {
      grid-column: 2;
      grid-row: 1 / span 9;
    }
    .ch-ledger > :is(.nothing, .problem) {
      grid-column: 1 / -1;
    }
  }
</style>
