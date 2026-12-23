<script lang="ts">
  import type { ChoreLensId } from '../types';

  // Which chores are on the board (Up for grabs, Mine, All), and the three other ways to look at them.
  // Switching never fetches. The pin makes the view on screen the one Chores opens on, kept on the server
  // so it follows the person to their other devices.

  interface Props {
    /** The active lens id (read from the store). */
    active: ChoreLensId;
    /** The user's persisted default lens (null ⇒ Up-for-grabs, resolved upstream). */
    defaultLens: ChoreLensId;
    /** True while a default-view PATCH is in flight (disables the control). */
    saving: boolean;
    /** Set the active lens (writes the store). Switching never refetches (M11). */
    onSelect: (lens: ChoreLensId) => void;
    /** Pin the active lens as the roaming default (PATCH /me/default-view). */
    onSetDefault: (lens: ChoreLensId) => void;
  }

  let { active, defaultLens, saving, onSelect, onSetDefault }: Props = $props();

  const LENS_LABEL: Record<ChoreLensId, string> = {
    'up-for-grabs': 'Up for grabs',
    mine: 'Mine',
    'needs-attention': 'All',
    rooms: 'Rooms',
    // The history lens (Phase 15) — the canonical id stays `recap`; this is a
    // DISPLAY relabel only (it now opens on the ledger with a logbook sub-toggle).
    recap: 'Look back',
    equity: 'Board load',
  };

  // The primary segmented filters (board filters) vs the secondary organizers.
  const PRIMARY: ChoreLensId[] = ['up-for-grabs', 'mine', 'needs-attention'];
  const SECONDARY: ChoreLensId[] = ['rooms', 'recap', 'equity'];

  let isActiveDefault = $derived(active === defaultLens);
</script>

{#snippet pin(lens: ChoreLensId)}
  {#if lens === defaultLens && lens !== active}<span class="dot" title="Your default view"><span class="hidden">Your default view</span></span>{/if}
{/snippet}

<div class="views slides">
  <div class="choices" role="tablist" aria-label="Board filter">
    {#each PRIMARY as lens (lens)}
      <button type="button" role="tab" aria-selected={lens === active} onclick={() => onSelect(lens)}>{LENS_LABEL[lens]}{@render pin(lens)}</button>
    {/each}
  </div>
  <div class="choices" role="group" aria-label="Other views">
    {#each SECONDARY as lens (lens)}
      <button type="button" aria-pressed={lens === active} onclick={() => onSelect(lens)}>{LENS_LABEL[lens]}{@render pin(lens)}</button>
    {/each}
  </div>
  {#if !isActiveDefault}
    <button type="button" class="b-text pin" onclick={() => onSetDefault(active)} disabled={saving} title="Open onto “{LENS_LABEL[active]}” by default">
      {saving ? 'Saving…' : 'Set as default'}
    </button>
  {/if}
</div>

<style>
  .views {
    display: flex;
    align-items: center;
    gap: 14px;
    margin-bottom: 14px;
  }
  .pin {
    flex: none;
    min-height: 44px;
    color: var(--text-soft);
    font-weight: 500;
    white-space: nowrap;
  }
  .dot {
    width: 7px;
    height: 7px;
    border-radius: 50%;
    background: var(--brass);
  }
  .hidden {
    position: absolute;
    width: 1px;
    height: 1px;
    overflow: hidden;
    clip-path: inset(50%);
  }
  @media (max-width: 959.98px) {
    .views {
      gap: 3px;
      margin: 0 -16px 10px;
      padding: 0 16px;
    }
  }
</style>
