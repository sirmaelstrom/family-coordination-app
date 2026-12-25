<script lang="ts">
  import Dish, { toneOf } from '#lib/tonight/Dish.svelte';
  import { fitName, typeset } from '#lib/tonight/type.ts';
  import { flight } from '#lib/tonight/morph.svelte.ts';
  import { cookbook } from '../cookbook.svelte';
  import { dishName } from '../dinner';
  import { planner, slotName } from '../planner.svelte';

  // One night's dinner: the picture, then what it is, who it's for, and the way in. `wide` is the day being looked
  // at: its picture opens the recipe and it has its buttons. A narrow one, on the desktop's wall, just shows itself:
  // its name, where every other day has its name, over its photo; or with no photo one card from top to bottom.

  interface Props {
    date: string;
    today: string;
    wide: boolean;
    /** Next to the day being looked at, showing only at the edge: the small copy of its photo is enough. */
    glimpse?: boolean;
    onSelect?: () => void;
  }

  let { date, today, wide, glimpse = false, onSelect }: Props = $props();

  const slot = $derived({ date, meal: 'dinner' as const });
  const dishes = $derived(planner.at(slot));
  const main = $derived(dishes[0]);
  const sides = $derived(dishes.slice(1));
  const people = $derived(planner.people(slot));
  const now = $derived(date === today);
  const notes = $derived(dishes.map((d) => d.notes).filter(Boolean));
  const hasPhoto = $derived(!!main.recipe?.imagePath);
  const card = $derived(!wide && !now && !hasPhoto);
  let width = $state(0);
  /** Across the wall names are read side by side, so none is set much larger than the rest. */
  const LARGEST = 25;
</script>

{#snippet picture()}
  <Dish
    name={dishName(main)}
    imagePath={main.recipe?.imagePath ?? null}
    seed={main.recipe?.recipeId ?? 0}
    contents={main.recipe ? cookbook.contents(main.recipe.recipeId) : []}
    plain={!main.recipe}
    tile={glimpse}
    inset={wide ? 24 : 12}
    largest={wide ? undefined : LARGEST}
    flying={wide && flight.recipeId != null && flight.recipeId === main.recipe?.recipeId}
  />
{/snippet}

<div class="dinner {card ? toneOf(main.recipe?.recipeId ?? 0, !main.recipe) : ''}" class:wide class:card class:now class:on-now={now} class:past={date < today} bind:clientWidth={width}>
  {#if wide && main.recipe}
    <button type="button" class="picture" aria-label="Open {dishName(main)}" onclick={() => planner.openRecipe(main)}>{@render picture()}</button>
  {:else}
    <div class="picture">{@render picture()}</div>
  {/if}

  <div class="panel">
    {#if wide}<p class="when">{now ? 'Tonight’s dinner' : slotName(slot)}</p>{/if}
    <h2 class:sr-only={!hasPhoto} style:font-size={wide ? undefined : `${Math.min(LARGEST, fitName(dishName(main), width, 190, 12))}px`}>{typeset(dishName(main))}</h2>
    <div class="rest">
      {#each sides as side (side.entryId)}<p class="side">{typeset(dishName(side), width ? (wide ? (width - 48) / 18 : (width - 24) / 16) : undefined)}</p>{/each}
      {#each notes as note, i (i)}<p class="note">{note}</p>{/each}
      {#if people != null}<p class="for">Cooking for&nbsp;{people}</p>{/if}
    </div>
    {#if wide}
      <div class="ways">
        {#if main.recipe}
          <button type="button" class={now ? 'b-now' : 'b-plain'} onclick={() => planner.openRecipe(main, true)}>Start cooking</button>
        {/if}
        <button type="button" class="b-plain" onclick={() => (planner.editing = slot)}>Change</button>
      </div>
    {/if}
  </div>

  {#if !wide}
    <button type="button" class="select" aria-label="{slotName(slot)}: {dishes.map(dishName).join(', ')}" onclick={onSelect}></button>
  {/if}
</div>

<style>
  .dinner {
    position: relative;
    display: flex;
    flex-direction: column;
    min-height: 0;
    min-width: 0;
    height: 100%;
    background: var(--paper);
    color: var(--text);
  }
  .now {
    background: var(--now);
    color: var(--on-now);
  }
  .card {
    background: var(--card);
    color: var(--card-text);
  }
  .picture {
    flex: 1 1 0;
    display: block;
    min-height: 170px;
    padding: 0;
    border: 0;
    background: none;
    overflow: hidden;
  }
  button.picture {
    cursor: pointer;
  }
  .picture,
  .select {
    --focus: var(--brass);
  }
  .picture:focus-visible {
    outline-offset: -4px;
  }
  .panel {
    flex: none;
    padding: 18px 24px 20px;
  }
  p {
    margin: 0;
  }
  .when {
    margin-bottom: 4px;
    font: 500 1rem/1.3 var(--ui);
    color: var(--text-soft);
  }
  h2 {
    margin: 0;
    font: 650 1.875rem/1.08 var(--dish);
    letter-spacing: -0.018em;
    text-wrap: balance;
    overflow-wrap: anywhere;
    display: -webkit-box;
    -webkit-box-orient: vertical;
    -webkit-line-clamp: 3;
    line-clamp: 3;
    overflow: hidden;
    padding-bottom: 0.12em;
  }
  .side,
  .note,
  .for {
    margin-top: 6px;
    font: 500 1rem/1.35 var(--ui);
    text-wrap: pretty;
  }
  /* Another dish is set as a dish; a note is set apart from them by the rule beside it. */
  .side {
    padding-bottom: 0.12em;
    font: 600 1.125rem/1.2 var(--dish);
    overflow-wrap: anywhere;
  }
  .note {
    padding-left: 10px;
    box-shadow: inset 2px 0 0 currentColor;
    color: var(--text-soft);
    hyphens: auto;
    overflow-wrap: anywhere;
  }
  .side,
  .note {
    display: -webkit-box;
    -webkit-box-orient: vertical;
    -webkit-line-clamp: 5;
    line-clamp: 5;
    overflow: hidden;
  }
  .now :is(.when, .note) {
    color: var(--on-now-soft);
  }
  .ways {
    display: flex;
    gap: 8px;
    margin-top: 16px;
  }
  .ways > :first-child {
    flex: 1;
  }
  .ways button {
    padding-inline: 14px;
    white-space: nowrap;
  }

  /* On the wall, unselected: the week's names stand side by side along the top, and every photo starts and ends on
     one line. */
  .dinner:not(.wide) .picture {
    min-height: 0;
  }
  .dinner:not(.wide) .rest {
    display: flex;
    flex-direction: column;
    padding: 10px 12px 14px;
  }
  .dinner:not(.wide, .card) {
    display: grid;
    grid-template-rows: subgrid;
    grid-row: 1 / -1;
  }
  .dinner:not(.wide, .card) .panel {
    display: contents;
  }
  .dinner:not(.wide, .card) .picture {
    grid-row: 2;
  }
  .dinner:not(.wide, .card) .rest {
    grid-row: 3;
  }
  .card .panel {
    padding: 0;
  }
  .dinner:not(.wide) h2:not(:global(.sr-only)) {
    grid-row: 1;
    padding: 12px 12px 14px;
    line-height: 1.06;
    letter-spacing: -0.015em;
    -webkit-line-clamp: 5;
    line-clamp: 5;
  }
  .dinner:not(.wide) :is(.note, .for) {
    font-size: 0.9375rem;
    line-height: 1.3;
  }
  .dinner:not(.wide) .side {
    margin-top: 9px;
    font-size: 1rem;
  }
  /* "Cooking for" stands on one line across the week. */
  .dinner:not(.wide) .for {
    margin-top: auto;
    padding-top: 6px;
  }
  .dinner:not(.wide, .card) .for {
    color: var(--text-soft);
  }
  .dinner:not(.wide).now .for {
    color: var(--on-now-soft);
  }
  .card :is(.note, .for) {
    color: inherit;
  }
  .select {
    position: absolute;
    inset: 0;
    border: 0;
    background: none;
    cursor: pointer;
  }
  .select:focus-visible {
    outline-offset: -4px;
  }
</style>
