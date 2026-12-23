<script lang="ts">
  import { capital, dishName, MEAL_NAME } from '../dinner';
  import { typeset } from '#lib/tonight/type.ts';
  import { planner, slotName } from '../planner.svelte';
  import type { MealType } from '../types';

  // Breakfast, lunch or a snack: one line under the dinner.

  interface Props {
    date: string;
    meal: MealType;
    /** The row already says which meal this is. */
    bare?: boolean;
  }

  let { date, meal, bare = false }: Props = $props();
  const slot = $derived({ date, meal });
  const dishes = $derived(planner.at(slot));
  const names = $derived(dishes.map(dishName).join(', '));
  let width = $state(0);
</script>

<button type="button" class:bare bind:clientWidth={width} aria-label="{slotName(slot)}: {names || 'Add'}" onclick={() => planner.open(slot)}>
  {#if !bare}<span class="meal">{capital(MEAL_NAME[meal])}</span>{/if}
  <span class="what" class:none={!names}>{typeset(names, width ? (width - 24) / 16 : undefined) || 'Add'}</span>
</button>

<style>
  button {
    display: grid;
    align-content: start;
    gap: 2px;
    width: 100%;
    height: 100%;
    min-height: 58px;
    min-width: 0;
    padding: 11px 12px 10px;
    border: 0;
    background: var(--paper);
    color: var(--text);
    text-align: left;
    cursor: pointer;
    touch-action: manipulation;
  }
  .bare {
    align-content: center;
    min-height: 52px;
    padding: 7px 12px 6px;
  }
  @media (hover: hover) {
    button:hover {
      background: color-mix(in srgb, var(--paper) 94%, var(--text));
    }
  }
  /* On the wall an empty one is only its word: ten empty boxes would be ten things to look at. */
  .bare:has(.none):not(:hover) {
    background: none;
  }
  button:focus-visible {
    outline-offset: -4px;
  }
  .meal {
    font: 500 0.875rem/1.2 var(--ui);
    color: var(--text-soft);
  }
  .what {
    font: 600 1rem/1.2 var(--dish);
    display: -webkit-box;
    -webkit-box-orient: vertical;
    -webkit-line-clamp: 3;
    line-clamp: 3;
    overflow: hidden;
    padding-bottom: 0.12em;
    overflow-wrap: anywhere;
  }
  .none {
    font: 500 1rem/1.2 var(--ui);
    color: var(--text-soft);
  }
</style>
