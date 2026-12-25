<script lang="ts">
  import { dropSecondTap } from '#lib/shared/tap.ts';
  import Dish from '#lib/tonight/Dish.svelte';
  import { cookbook } from '../cookbook.svelte';
  import { planner, slotName } from '../planner.svelte';

  // A night with nothing planned. Quiet, with the way to fill it in the middle and three favourites nobody has had
  // lately underneath: one tap on a picture and the night is done.

  interface Props {
    date: string;
    today: string;
    wide: boolean;
    /** In view, or next to it. The pictures of a night further off wait. */
    near?: boolean;
  }

  let { date, today, wide, near = true }: Props = $props();

  const slot = $derived({ date, meal: 'dinner' as const });
  const ideas = $derived(wide && cookbook.ready ? planner.ideasFor(date) : []);
</script>

<div class="gap" class:wide>
  <button type="button" class="add" aria-label={wide ? undefined : `Add dinner, ${slotName(slot)}`} onclick={() => planner.fill(slot)}>
    {#if wide}<span class="when">{date === today ? 'Tonight’s dinner' : slotName(slot)}</span>{/if}
    <span class="big">
      <svg viewBox="4 4 32 32" aria-hidden="true"><path d="M20 6v28M6 20h28" /></svg>
      Add dinner
    </span>
  </button>
  {#if ideas.length}
    <ul onclickcapture={dropSecondTap}>
      {#each ideas as r (r.recipeId)}
        <li>
          <button type="button" aria-label="Add {r.name}" onclick={() => planner.put(slot, { recipeId: r.recipeId })}>
            <span class="pic"><Dish name={r.name} imagePath={r.imagePath} seed={r.recipeId} contents={r.ingredientPreview} tile lazy={!near} /></span>
            {#if r.imagePath}<span class="name">{r.name}</span>{/if}
          </button>
        </li>
      {/each}
    </ul>
  {/if}
</div>

<style>
  /* Hollow, and only as tall as what it says: the night is empty. */
  .gap {
    align-self: start;
    display: flex;
    flex-direction: column;
    min-height: 0;
    border: 1.5px solid var(--color-line-strong);
    color: var(--text);
  }
  .gap.wide {
    align-self: stretch;
    height: 100%;
    border: 0;
    background: var(--paper);
  }
  button {
    border: 0;
    background: none;
    color: inherit;
    cursor: pointer;
    touch-action: manipulation;
  }
  button:focus-visible {
    outline-offset: -4px;
  }
  .add {
    flex: 1;
    display: flex;
    flex-direction: column;
    padding: 12px 11px 14px;
    text-align: left;
  }
  @media (hover: hover) {
    .add:hover {
      background: var(--color-action-hover);
    }
  }
  .when {
    font: 500 1rem/1.3 var(--ui);
    color: var(--text-soft);
  }
  .big {
    display: grid;
    gap: 10px;
    font: 600 1rem/1.2 var(--ui);
    color: var(--text-soft);
  }
  .big svg {
    width: 19px;
    height: 19px;
    fill: none;
    stroke: currentColor;
    stroke-width: 3.4;
    stroke-linecap: round;
  }
  .wide .add {
    min-height: 130px;
    padding: 18px 24px 20px;
  }
  .wide .big {
    margin: auto 0;
    display: flex;
    align-items: center;
    gap: 14px;
    color: var(--text);
    font: 650 2.25rem/1.1 var(--dish);
    letter-spacing: -0.02em;
  }
  .wide .big svg {
    width: 27px;
    height: 27px;
    stroke-width: 3.4;
  }
  ul {
    --light: var(--choice);
    flex: 1.7;
    list-style: none;
    display: grid;
    grid-template-columns: repeat(3, minmax(0, 1fr));
    grid-template-rows: minmax(0, 1fr) auto;
    column-gap: 3px;
    margin: 0;
    padding: 0;
  }
  li,
  li button {
    display: grid;
    grid-row: 1 / -1;
    grid-template-rows: subgrid;
    min-width: 0;
    min-height: 0;
  }
  li button {
    width: 100%;
    padding: 0;
    text-align: left;
  }
  .pic {
    display: block;
    min-height: 124px;
  }
  .pic:last-child {
    grid-row: 1 / -1;
  }
  .name {
    display: -webkit-box;
    -webkit-box-orient: vertical;
    -webkit-line-clamp: 3;
    line-clamp: 3;
    overflow: hidden;
    align-self: start;
    margin: 9px 8px 12px 10px;
    font: 600 0.9375rem/1.2 var(--dish);
  }
</style>
