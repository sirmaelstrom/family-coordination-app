<script lang="ts">
  import type { NeedsAttentionSection } from '../state.svelte';
  import type { ChoreDto, ChoreLensId } from '../types';
  import ChoreCard from './ChoreCard.svelte';

  // ───────────────────────────────────────────────────────────────────────
  // The unified board (Phase 14 — Model A board IA). It ALWAYS sections by
  // attention (Falling behind → Due now → Coming up, dirtiest-first). The active
  // PRIMARY FILTER (Up for grabs / Mine / All) decides WHICH chore set is
  // sectioned — that selection happens upstream in the store (`boardSections`),
  // so this component just renders whatever sections it's handed.
  //
  // ⚠ M11: the sections are a CLIENT-SIDE grouping of the ONE board payload — no
  // fetch on filter switch. ⚠ M5/M6: ordering + bucketing read the SERVER
  // `dueState`; no client dueness recompute.
  //
  // `filterLens` is used ONLY to pick the empty-state copy for the active filter.
  // ───────────────────────────────────────────────────────────────────────

  interface Props {
    sections: NeedsAttentionSection[];
    /** The active primary filter — drives the empty-state copy only. */
    filterLens: ChoreLensId;
    currentUserId: number;
    /** Total chores in the active filter's set BEFORE the section split (empty state). */
    totalChores: number;
    /** True while a mutation for the given chore id is in flight. */
    isPending: (choreId: number) => boolean;
    /**
     * Phase 15 R4′ (WP-03) — the up-for-grabs "Fits me" filter is actively narrowing the pile. When true the
     * board appends the provenance note, and (if any chores were hidden) the "N bigger lifts set aside" row.
     * Defaults false so every other lens/board renders exactly as before.
     */
    fitsMeActive?: boolean;
    /** Count of pile chores hidden by the active Fits-me filter (drives the set-aside row). */
    setAsideCount?: number;
    /** "Show them" — reveal the full pile (the store clears the Fits-me filter). */
    onShowSetAside?: () => void;
    onClaim: (chore: ChoreDto) => void;
    onDrop: (chore: ChoreDto) => void;
    onComplete: (chore: ChoreDto) => void;
    onHandOff: (chore: ChoreDto) => void;
    onTake: (chore: ChoreDto) => void;
    onAssign: (chore: ChoreDto) => void;
    onCommit: (chore: ChoreDto) => void;
    onLeave: (chore: ChoreDto) => void;
    onEdit: (chore: ChoreDto) => void;
    onSnooze: (chore: ChoreDto, request: { days?: number; until?: string | null }) => void;
  }

  let {
    sections,
    filterLens,
    currentUserId,
    totalChores,
    isPending,
    fitsMeActive = false,
    setAsideCount = 0,
    onShowSetAside,
    onClaim,
    onDrop,
    onComplete,
    onHandOff,
    onTake,
    onAssign,
    onCommit,
    onLeave,
    onEdit,
    onSnooze,
  }: Props = $props();

  // The active filter's set is empty when its pre-section count is 0 (equivalent
  // to every section being empty). Drive the empty state off `totalChores` so the
  // count the store computed is the single source for "is the board empty".
  let hasVisible = $derived(totalChores > 0);

  // Empty-state copy per active primary filter.
  const EMPTY_COPY: Record<ChoreLensId, { head: string; body: string }> = {
    'up-for-grabs': { head: 'Nothing up for grabs.', body: 'Every chore has someone on it. Nice.' },
    mine: { head: 'Nothing on your plate.', body: "You're not holding any chores right now." },
    'needs-attention': { head: 'All clear.', body: 'No active chores right now.' },
    // The organizers (rooms/equity/recap) never render this board, but the map must be total.
    rooms: { head: 'All clear.', body: 'No active chores right now.' },
    equity: { head: 'All clear.', body: 'No active chores right now.' },
    recap: { head: 'All clear.', body: 'No active chores right now.' },
  };
  let emptyCopy = $derived(EMPTY_COPY[filterLens] ?? EMPTY_COPY['needs-attention']);
</script>

<div class="ch-board">
  {#if hasVisible}
    {#each sections as section (section.id)}
      <section class="ch-section">
        <header class="ch-section-head">
          <h2 class="ch-section-title">{section.title}</h2>
          <span class="ch-section-count">{section.chores.length}</span>
        </header>
        <div class="ch-section-cards">
          {#each section.chores as chore (chore.id)}
            <ChoreCard
              {chore}
              {currentUserId}
              pending={isPending(chore.id)}
              {onClaim}
              {onDrop}
              {onComplete}
              {onHandOff}
              {onTake}
              {onAssign}
              {onCommit}
              {onLeave}
              {onEdit}
              {onSnooze}
            />
          {/each}
        </div>
      </section>
    {/each}
  {:else}
    <div class="nothing">
      <b>{emptyCopy.head}</b>
      <p>{emptyCopy.body}</p>
    </div>
  {/if}

  {#if fitsMeActive}
    <!--
      Phase 15 R4′ (WP-03) — the "Fits me" escape hatch + provenance. The filter is
      never a wall: any bigger lifts it set aside stay one tap away. The subject of
      every string here is the CHORE ("bigger lifts") and the viewer's OWN setting —
      never "you can't do this" (VD.4). Rendered only while the filter is active.
    -->
    {#if setAsideCount > 0}
      <div class="ch-set-aside">
        <span>{setAsideCount} bigger lift{setAsideCount === 1 ? '' : 's'} set aside</span>
        <button type="button" class="b-plain" onclick={() => onShowSetAside?.()}>
          Show {setAsideCount === 1 ? 'it' : 'them'}
        </button>
      </div>
    {/if}
    <p class="ch-fit-note">
      Filtered to chores that fit your current capacity setting.
    </p>
  {/if}
</div>

<style>
  /* Wide: the sections stand side by side. Phones: one under the other, edge to edge. */
  .ch-board {
    display: flex;
    flex-wrap: wrap;
    align-items: flex-start;
    gap: 22px 18px;
  }
  .ch-section {
    flex: 1 1 380px;
    min-width: 0;
    max-width: 640px;
  }
  .ch-section-head {
    display: flex;
    align-items: baseline;
    gap: 10px;
    padding: 4px 0 8px;
  }
  .ch-section-title {
    margin: 0;
    font-size: 1.25rem;
    line-height: 1.2;
  }
  .ch-section-count {
    color: var(--text-soft);
    font-size: 1.0625rem;
    font-weight: 600;
  }
  .ch-section-cards {
    display: grid;
    gap: 3px;
  }
  .ch-set-aside {
    flex: 1 0 100%;
    display: flex;
    align-items: center;
    gap: 14px;
    color: var(--text-soft);
  }
  .ch-fit-note {
    flex: 1 0 100%;
    margin: 0;
    color: var(--text-soft);
  }
  @media (max-width: 959.98px) {
    .ch-board {
      display: block;
    }
    .ch-section {
      max-width: none;
      margin: 0 -16px 18px;
    }
    .ch-section-head {
      padding: 8px 16px;
    }
    .ch-set-aside {
      margin-bottom: 12px;
    }
  }
</style>
