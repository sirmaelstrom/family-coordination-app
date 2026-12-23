<script lang="ts">
  import { dayLong, monthDay, weekDays, weekdayLong, weekdayShort } from '../dates';
  import { capital, MEAL_NAME } from '../dinner';
  import { planner } from '../planner.svelte';
  import type { MealPlanEntryDto, MealType } from '../types';
  import Dinner from './Dinner.svelte';
  import Gap from './Gap.svelte';
  import OtherMeal from './OtherMeal.svelte';

  // The desktop's week: seven tall pictures side by side, the day in view opened wide. Drag one onto another day to
  // move it there; if that day has a dinner the two trade places.

  interface Props {
    weekStart: string;
    date: string;
    today: string;
    meals: MealType[];
    onSelect: (date: string) => void;
  }

  let { weekStart, date, today, meals, onSelect }: Props = $props();

  const days = $derived(weekDays(weekStart));
  const columns = $derived(days.map((d) => (d === date ? '2.7fr' : '1fr')).join(' '));

  let dragged = $state<string | null>(null);
  /** The dinner as it was when it was picked up. */
  let seen: MealPlanEntryDto[] = [];
  let over = $state<string | null>(null);

  function drop(e: DragEvent, day: string): void {
    e.preventDefault();
    const from = dragged;
    dragged = over = null;
    if (from && from !== day) void planner.move({ date: from, meal: 'dinner' }, { date: day, meal: 'dinner' }, { seen });
  }
</script>

<div class="wall" style:grid-template-columns={columns} style:--meals={meals.length}>
  {#each days as day (day)}
    {@const filled = planner.at({ date: day, meal: 'dinner' }).length > 0}
    {@const wide = day === date}
    <!-- svelte-ignore a11y_no_noninteractive_element_interactions, a11y_no_static_element_interactions -->
    <section
      class:wide
      class:now={day === today}
      class:past={day < today}
      class:over={over === day && dragged !== day}
      class:dragged={dragged === day}
      ondragover={(e) => {
        if (!dragged) return;
        e.preventDefault();
        over = day;
      }}
      ondragleave={() => over === day && (over = null)}
      ondrop={(e) => drop(e, day)}
    >
      <button type="button" class="head" aria-label={dayLong(day)} aria-current={wide ? 'date' : undefined} onclick={() => onSelect(day)}>
        <b>{day === today ? 'Today' : wide ? weekdayLong(day) : weekdayShort(day)}</b>
        <span>{monthDay(day)}</span>
      </button>
      <!-- svelte-ignore a11y_no_static_element_interactions -->
      <div
        class="dinner"
        draggable={filled}
        ondragstart={(e) => {
          dragged = day;
          seen = planner.at({ date: day, meal: 'dinner' });
          e.dataTransfer?.setData('text/plain', day);
        }}
        ondragend={() => (dragged = over = null)}
      >
        {#if filled}
          <Dinner date={day} {today} {wide} onSelect={() => onSelect(day)} />
        {:else}
          <Gap date={day} {today} {wide} />
        {/if}
      </div>
      {#each meals as meal (meal)}
        <span class="meal" aria-hidden="true">{day === days[0] ? capital(MEAL_NAME[meal]) : ''}</span>
        <OtherMeal date={day} {meal} bare />
      {/each}
    </section>
  {/each}
</div>

<style>
  .wall {
    display: grid;
    /* The day, the dinner's name, its picture, the caption, then a label and a line for each other meal. */
    grid-template-rows: auto auto minmax(0, 1fr) auto repeat(var(--meals), auto auto);
    gap: 0 6px;
    height: 100%;
    transition: grid-template-columns var(--glide);
  }
  section {
    display: grid;
    grid-row: 1 / -1;
    grid-template-rows: subgrid;
    min-width: 0;
    --light: var(--after);
  }
  .past {
    --light: var(--before);
  }
  .now,
  .wide,
  section:hover {
    --light: var(--lit);
  }
  .head {
    display: flex;
    align-items: baseline;
    gap: 8px;
    min-height: 44px;
    padding: 12px 0 8px;
    border: 0;
    background: none;
    color: var(--text-soft);
    font: 500 0.9375rem/1.2 var(--ui);
    text-align: left;
    white-space: nowrap;
    overflow: hidden;
    cursor: pointer;
  }
  .head b {
    font-size: 1.0625rem;
    font-weight: 650;
    color: var(--text);
  }
  .meal {
    min-height: 1.6em;
    padding: 10px 0 5px;
    font: 500 0.875rem/1.2 var(--ui);
    color: var(--text-soft);
  }
  .dinner {
    display: grid;
    grid-row: span 3;
    grid-template-rows: subgrid;
    min-height: 0;
    min-width: 0;
    overflow: hidden;
  }
  .dinner > :global(*) {
    grid-row: 1 / -1;
  }
  .dinner[draggable='true'] {
    cursor: grab;
  }
  .dragged .dinner {
    opacity: 0.4;
  }
  .over .dinner {
    outline: 4px solid var(--brass);
    outline-offset: -4px;
  }
  .over .dinner > :global(*) {
    pointer-events: none;
  }
  /* The other meals keep to the dinner's own margin. */
  .wide > :global(.bare) {
    padding-left: 24px;
  }
  .wide :global(h2) {
    font-size: 2.25rem;
  }
</style>
