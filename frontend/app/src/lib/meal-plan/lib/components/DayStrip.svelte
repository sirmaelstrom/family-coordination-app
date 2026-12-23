<script lang="ts">
  import { dayLong, weekdayShort } from '../dates';
  import { dishName, mainDish } from '../dinner';
  import type { MealType } from '../types';
  import { planner } from '../planner.svelte';
  import Dish from '#lib/tonight/Dish.svelte';

  // Seven dinners in one glance, under the thumb. The day in view sits on ink.

  interface Props {
    days: string[];
    selected: string;
    today: string;
    /** The meal a press is about; the pictures are always the dinners. */
    meal?: MealType;
    /** What a press does, for a screen reader, given the day and what is planned there. */
    says?: (date: string, dish: string | null) => string;
    onPick: (date: string) => void;
  }

  let { days, selected, today, meal = 'dinner', says, onPick }: Props = $props();

  function describe(date: string): string {
    const there = mainDish(planner.at({ date, meal }));
    const dish = there ? dishName(there) : null;
    return says?.(dayLong(date), dish) ?? `Show ${dayLong(date)}: ${dish ?? `no ${meal} planned`}`;
  }
</script>

<div class="strip">
  {#each days as date (date)}
    {@const main = mainDish(planner.at({ date, meal: 'dinner' }))}
    <button
      type="button"
      class:on={date === selected}
      class:today={date === today}
      class:past={date < today}
      aria-label={describe(date)}
      aria-current={date === selected ? 'date' : undefined}
      onclick={() => onPick(date)}
    >
      <span class="plate" class:gap={!main}>
        {#if main}
          <Dish
            name={dishName(main)}
            imagePath={main.recipe?.imagePath ?? null}
            seed={main.recipe?.recipeId ?? 0}
            plain={!main.recipe}
            thumb
          />
        {:else}
          <svg viewBox="0 0 20 20" aria-hidden="true"><path d="M4 10h12M10 4v12" /></svg>
        {/if}
      </span>
      <span class="day">{date === today ? 'Today' : weekdayShort(date)}</span>
    </button>
  {/each}
</div>

<style>
  button {
    --light: var(--after);
  }
  .past {
    --light: var(--before);
  }
  .on {
    --light: var(--lit);
  }
  .strip {
    display: grid;
    grid-template-columns: repeat(7, minmax(0, 1fr));
    padding: 0 8px;
  }
  button {
    display: grid;
    justify-items: center;
    gap: 4px;
    padding: 6px 0 5px;
    border: 0;
    border-radius: 8px;
    background: none;
    color: var(--text-soft);
    font: 500 0.875rem/1.1 var(--ui);
    cursor: pointer;
    touch-action: manipulation;
    transition: background-color var(--quick);
  }
  .plate {
    display: grid;
    width: 42px;
    height: 42px;
    border-radius: 6px;
    overflow: hidden;
  }
  .today .day {
    font-weight: 700;
    color: var(--text);
  }
  .on {
    background: var(--now);
  }
  .on .day,
  .on.today .day {
    color: var(--on-now);
  }
  .gap {
    place-items: center;
    color: var(--text-soft);
    box-shadow: inset 0 0 0 1.5px var(--color-line-strong);
  }
  .on .gap {
    color: var(--on-now);
    box-shadow: inset 0 0 0 1.5px var(--on-now-soft);
  }
  svg {
    width: 20px;
    height: 20px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2;
    stroke-linecap: round;
  }
</style>
