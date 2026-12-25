<script lang="ts">
  import { Deck, edgeTapped } from '#lib/tonight/motion.ts';
  import { addDays, addWeeks, weekDays } from '../dates';
  import { planner } from '../planner.svelte';
  import type { MealType } from '../types';
  import Dinner from './Dinner.svelte';
  import Gap from './Gap.svelte';
  import OtherMeal from './OtherMeal.svelte';
  import { shortRange } from '../dinner';

  // The phone's week: one day fills the screen, yesterday and tomorrow show at the edges. Past Sunday is the next
  // week's door, so the strip never ends.

  interface Props {
    weekStart: string;
    date: string;
    today: string;
    meals: MealType[];
    /** The day nearest the middle, while it moves. */
    onNear: (date: string) => void;
    /** Where it came to rest. */
    onSettle: (date: string) => void;
  }

  let { weekStart, date, today, meals, onNear, onSettle }: Props = $props();

  const days = $derived(weekDays(weekStart));
  /** Slide 0 is last week's Sunday, slide 8 next week's Monday. */
  const dateAt = (slide: number): string => addDays(weekStart, slide - 1);
  /** The day nearest the middle. The others are glimpses: their pictures show at the edges, not their cut-off words. */
  let nearest = $derived(date);
  const deck = new Deck(
    (slide) => onSettle(dateAt(slide)),
    (slide) => {
      if (!days.includes(dateAt(slide))) return;
      nearest = dateAt(slide);
      onNear(nearest);
    },
  );

  $effect(() => deck.show(days.indexOf(date) + 1));

  function tapEdge(e: MouseEvent): void {
    const way = edgeTapped(e);
    if (way) onSettle(addDays(date, way));
  }
</script>

<!-- The strip of days under this does the same from a keyboard. -->
<!-- svelte-ignore a11y_click_events_have_key_events, a11y_no_static_element_interactions -->
<div class="deck" {@attach deck.attach} onclick={tapEdge}>
  <button type="button" class="door" onclick={() => onSettle(addDays(weekStart, -1))}>
    <span>{shortRange(addWeeks(weekStart, -1))}</span>
  </button>
  {#each days as day, i (day)}
    <section class="slide" class:past={day < today} class:glimpse={day !== nearest} inert={day !== date}>
      <div class="dinner">
        {#if planner.at({ date: day, meal: 'dinner' }).length}
          <Dinner date={day} {today} wide glimpse={day !== nearest} />
        {:else}
          <Gap date={day} {today} wide near={Math.abs(i - days.indexOf(nearest)) <= 1} />
        {/if}
      </div>
      <div class="others">
        {#each meals as meal (meal)}<OtherMeal date={day} {meal} />{/each}
      </div>
    </section>
  {/each}
  <button type="button" class="door next" onclick={() => onSettle(addDays(weekStart, 7))}>
    <span>{shortRange(addWeeks(weekStart, 1))}</span>
  </button>
</div>

<style>
  .deck {
    position: relative;
    display: flex;
    gap: 6px;
    height: 100%;
    padding: 0 30px;
    overflow-x: auto;
    overflow-y: hidden;
    overscroll-behavior-x: contain;
    scroll-snap-type: x mandatory;
    scrollbar-width: none;
  }
  .slide,
  .door {
    flex: none;
    width: 100%;
    height: 100%;
    scroll-snap-align: center;
    scroll-snap-stop: always;
  }
  .slide {
    display: flex;
    flex-direction: column;
    gap: 3px;
    overflow-y: auto;
    scrollbar-width: none;
    --light: var(--after);
  }
  .past {
    --light: var(--before);
  }
  .slide:not(.glimpse) {
    --light: var(--lit);
  }
  .slide :global(li .name) {
    transition: opacity var(--quick);
  }
  .glimpse :global(li .name) {
    opacity: 0;
  }
  .dinner {
    flex: 1 0 auto;
    height: 0;
    min-height: 420px;
  }
  .others {
    flex: none;
    display: flex;
    background: var(--paper);
  }
  .others > :global(*) {
    flex: 1;
  }
  /* In line with the dinner's own words. */
  .others > :global(:first-child) {
    padding-left: 24px;
  }
  .door {
    display: flex;
    align-items: center;
    justify-content: flex-end;
    padding: 24px;
    border: 0;
    background: var(--paper);
    color: var(--text-soft);
    font: 650 1.75rem/1.1 var(--dish);
    cursor: pointer;
  }
  .door.next {
    justify-content: flex-start;
  }
</style>
