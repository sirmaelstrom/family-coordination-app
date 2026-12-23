<script lang="ts">
  // ───────────────────────────────────────────────────────────────────────
  // IconPicker (v1.2) — a tiny curated emoji palette, reused by the inline
  // "new room" form (room icon) and the chore add/edit sheets (chore icon).
  // Emoji match the island's existing visual language (room rollups already
  // render emoji icons). Pure presentational: the parent owns `value` and is
  // notified via `onSelect` — no internal state, no date math.
  // ───────────────────────────────────────────────────────────────────────
  interface Props {
    /** Currently-selected icon (emoji), or null for none. */
    value: string | null;
    /** Notified with the picked emoji, or '' when "none" is picked. */
    onSelect: (icon: string) => void;
    /** Optional preset palette override. */
    icons?: string[];
    /** Accessible group label. */
    label?: string;
    /** The words for "no icon", first in the row. Left out where an icon is required. */
    none?: string;
  }

  // Curated palette covering the standard household rooms people set up, plus
  // common chore icons. Grouped by area so a room icon is easy to find.
  const DEFAULT_ICONS = [
    // Kitchen & dining
    '🍳', '🍽️', '🥫', '☕',
    // Living, media & den
    '🛋️', '📺', '🔥',
    // Bedrooms & bath
    '🛏️', '🚿', '🛁', '🚽',
    // Kids
    '🧸', '🍼',
    // Work & study
    '💻', '📚',
    // Entry, closet, storage, stairs & utility
    '🚪', '🧥', '📦', '🪜', '🔧',
    // Garage, home & outdoors
    '🚗', '🏡', '🌳', '🪴', '🌿',
    // Pets
    '🐾', '🐶', '🐱',
    // Cleaning & chores
    '🧹', '🧺', '🧽', '🗑️', '🪟',
    // Other spaces
    '🪑', '🏋️',
  ];

  let { value, onSelect, icons = DEFAULT_ICONS, label = 'Icon', none }: Props = $props();
</script>

<div class="icons" role="group" aria-label={label}>
  {#if none}
    <button type="button" class="none" aria-pressed={!value} onclick={() => onSelect('')}>{none}</button>
  {/if}
  {#each icons as icon (icon)}
    <button type="button" aria-pressed={value === icon} aria-label={icon} onclick={() => onSelect(icon)}>{icon}</button>
  {/each}
</div>

<style>
  .icons {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(48px, 1fr));
    gap: 3px;
  }
  button {
    display: grid;
    place-items: center;
    min-width: 0;
    height: 48px;
    padding: 0;
    border: 0;
    background: var(--recess);
    color: var(--text);
    font: 500 1.375rem/1 var(--ui);
    cursor: pointer;
    touch-action: manipulation;
  }
  .none {
    grid-column: span 2;
    font-size: 1rem;
  }
  button:hover {
    background: var(--recess-deep);
  }
  button:focus-visible {
    outline-offset: -3px;
  }
  button[aria-pressed='true'] {
    background: var(--now);
    color: var(--on-now);
    box-shadow: inset 0 0 0 2px var(--on-now-soft);
  }
  /* Phones: two rows that slide sideways, so the rest of the form stays in view. */
  @media (max-width: 599.98px) {
    .icons {
      grid-template: repeat(2, 48px) / none;
      grid-auto-columns: 48px;
      grid-auto-flow: column;
      margin-right: calc(var(--edge, 20px) * -1);
      padding-right: var(--edge, 20px);
      overflow-x: auto;
      scrollbar-width: none;
    }
    .none {
      grid-column: span 2;
    }
  }
</style>
