<script lang="ts">
  import { dndzone, type DndEvent } from 'svelte-dnd-action';
  import { dropReplayedClick } from '#lib/shared/dnd.ts';
  import Dish from '#lib/tonight/Dish.svelte';
  import { typeset } from '#lib/tonight/type.ts';
  import { dayLong, monthDay, weekDays, weekdayShort } from '../dates';
  import { capital, dishName, MEAL_NAME } from '../dinner';
  import { planner, slotName } from '../planner.svelte';
  import type { MealPlanEntryDto, MealType } from '../types';

  // The phone's whole week on one screen, a row a day: its dinner, and which other meals are planned. The dinner opens
  // its recipe; the day opens the day. Press and hold a dinner to carry it to another night.

  interface Props {
    weekStart: string;
    today: string;
    onOpenDay: (date: string) => void;
  }

  let { weekStart, today, onOpenDay }: Props = $props();

  const days = $derived(weekDays(weekStart));
  const OTHERS: MealType[] = ['breakfast', 'lunch', 'snack'];

  const dinner = (date: string): MealPlanEntryDto[] => planner.at({ date, meal: 'dinner' });
  const others = (date: string): { meal: MealType; dish: MealPlanEntryDto }[] =>
    OTHERS.flatMap((meal) => planner.at({ date, meal }).slice(0, 1).map((dish) => ({ meal, dish })));

  function open(date: string): void {
    const [main] = dinner(date);
    if (main?.recipe) planner.openRecipe(main);
    else planner.open({ date, meal: 'dinner' });
  }

  // ── Carrying a dinner ─────────────────────────────────────────────────────
  /** One night's dinner as the drag library handles it: named after the night it came from, with what was on it then. */
  interface Carried {
    id: string;
    dishes: MealPlanEntryDto[];
  }
  const rest = $derived(
    Object.fromEntries(days.map((date): [string, Carried[]] => [date, dinner(date).length ? [{ id: date, dishes: dinner(date) }] : []])),
  );
  /** While one is held, each night shows exactly what the library put there, or the drop would be lost. */
  let held = $state.raw<Record<string, Carried[]> | null>(null);
  const shown = $derived(held ?? rest);

  function carry(date: string, items: Carried[]): void {
    held = { ...(held ?? rest), [date]: items };
  }

  function drop(date: string, items: Carried[]): void {
    const arrived = items.find((i) => i.id !== date);
    if (arrived) void planner.move({ date: arrived.id, meal: 'dinner' }, { date, meal: 'dinner' }, { seen: arrived.dishes });
    held = null;
  }
</script>

{#snippet also(date: string)}
  {@const side = others(date)}
  {#if side.length}<span class="also">+ {side.map((s) => MEAL_NAME[s.meal]).join(', ')}</span>{/if}
{/snippet}

<ol>
  {#each days as date (date)}
    {@const dishes = dinner(date)}
    {@const people = planner.people({ date, meal: 'dinner' })}
    {@const side = others(date)}
    <li class:now={date === today} class:past={date < today}>
      <button type="button" class="day" aria-label={['Open ' + dayLong(date), ...side.map((s) => `${capital(MEAL_NAME[s.meal])}: ${dishName(s.dish)}`)].join('. ')} onclick={() => onOpenDay(date)}>
        <b>{date === today ? 'Today' : weekdayShort(date)}</b>
        <span>{monthDay(date)}</span>
        {#if people}<span title="Cooking for {people}">For {people}</span>{/if}
      </button>
      <div class="cell">
        {#if !dishes.length}
          <button type="button" class="dinner" aria-label="Add dinner, {dayLong(date)}" onclick={() => planner.fill({ date, meal: 'dinner' })}>
            <span class="gap"><svg viewBox="0 0 20 20" aria-hidden="true"><path d="M4 10h12M10 4v12" /></svg></span>
            <span class="what"><span class="add">Add dinner</span>{@render also(date)}</span>
          </button>
        {/if}
        <div
          class="zone"
          class:empty={!dishes.length}
          use:dndzone={{
            items: shown[date],
            type: 'week-dinners',
            flipDurationMs: 150,
            dropTargetStyle: {},
            dropTargetClasses: ['here'],
            delayTouchStart: 250,
            zoneTabIndex: -1,
            zoneItemTabIndex: -1,
          }}
          onclickcapture={dropReplayedClick}
          onconsider={(e: CustomEvent<DndEvent<Carried>>) => carry(date, e.detail.items)}
          onfinalize={(e: CustomEvent<DndEvent<Carried>>) => drop(date, e.detail.items)}
        >
          {#each shown[date] as carried (carried.id)}
            {@const [main, ...sides] = carried.dishes}
            {@const notes = carried.dishes.flatMap((d) => d.notes || [])}
            <!-- The drag library takes what it holds out of the tab order, so the button is inside that. -->
            <div class="held">
              <button
                type="button"
                class="dinner"
                aria-label="{slotName({ date: carried.id, meal: 'dinner' })}: {carried.dishes.map(dishName).join(', ')}"
                onclick={() => open(carried.id)}
              >
                <span class="pic">
                  <Dish name={dishName(main)} imagePath={main.recipe?.imagePath ?? null} seed={main.recipe?.recipeId ?? 0} plain={!main.recipe} thumb />
                </span>
                <span class="what">
                  <span class="name">{typeset(dishName(main), 9.5)}</span>
                  {#if sides.length || notes.length}
                    <span class="with">{#if sides.length}<b>{sides.map((d) => typeset(dishName(d))).join(', ')}</b>{#if notes.length}<br />{/if}{/if}{notes.join('. ')}</span>
                  {/if}
                  {@render also(date)}
                </span>
              </button>
            </div>
          {/each}
        </div>
      </div>
    </li>
  {/each}
</ol>

<style>
  ol {
    list-style: none;
    display: flex;
    flex-direction: column;
    gap: 3px;
    margin: 0;
    padding: 0;
  }
  /* As tall as its words need, and an even share of what is left over. */
  li {
    flex: 1 0 auto;
    --light: var(--after);
    display: grid;
    grid-template-columns: 76px minmax(0, 1fr);
    min-height: 76px;
    background: var(--paper);
  }
  .past {
    --light: var(--before);
  }
  .now {
    flex-grow: 1.6;
    min-height: 92px;
    --light: var(--lit);
    background: var(--now);
    color: var(--on-now);
  }
  button {
    padding: 0;
    border: 0;
    background: none;
    color: inherit;
    text-align: left;
    cursor: pointer;
    touch-action: manipulation;
    -webkit-tap-highlight-color: transparent;
  }
  button:focus-visible {
    outline-offset: -4px;
  }
  .day {
    display: grid;
    align-content: center;
    gap: 2px;
    padding-left: 16px;
    color: var(--text-soft);
    font: 500 0.875rem/1.2 var(--ui);
    white-space: nowrap;
  }
  .day b {
    color: var(--text);
    font-size: 1rem;
    font-weight: 650;
  }
  .now .day,
  .now .day b {
    color: inherit;
  }
  .cell {
    display: grid;
    min-width: 0;
    min-height: 0;
  }
  .cell > * {
    grid-area: 1 / 1;
    min-width: 0;
    min-height: 0;
  }
  /* A dinner held over another night lies on top of what is there: the two would trade places. */
  .zone {
    display: grid;
    overflow: hidden;
  }
  /* An empty night takes a drop, and lets a tap through to the button under it. */
  .zone.empty {
    pointer-events: none;
  }
  .zone:global(.here) {
    outline: 2px solid var(--color-line-strong);
    outline-offset: -2px;
  }
  .held {
    grid-area: 1 / 1;
    display: grid;
    min-width: 0;
  }
  .dinner {
    display: grid;
    grid-template-columns: 84px minmax(0, 1fr);
    grid-template-rows: minmax(0, 1fr);
    align-items: center;
    gap: 14px;
    min-width: 0;
    width: 100%;
    height: 100%;
    background: var(--paper);
  }
  .now .dinner {
    background: var(--now);
    color: var(--on-now);
  }
  .pic,
  .gap {
    align-self: stretch;
    display: grid;
    min-height: 0;
  }
  .gap {
    place-items: center;
    color: var(--text-soft);
    box-shadow: inset 0 0 0 1.5px var(--color-line-strong);
  }
  .now .gap {
    color: inherit;
    box-shadow: inset 0 0 0 1.5px var(--on-now-soft);
  }
  .gap svg {
    width: 22px;
    height: 22px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2;
    stroke-linecap: round;
  }
  .what {
    display: grid;
    gap: 2px;
    min-width: 0;
    padding: 6px 12px 6px 0;
  }
  .name {
    display: -webkit-box;
    -webkit-box-orient: vertical;
    -webkit-line-clamp: 2;
    line-clamp: 2;
    overflow: hidden;
    padding-bottom: 0.12em;
    font: 650 1.125rem/1.14 var(--dish);
    letter-spacing: -0.01em;
    text-wrap: balance;
    overflow-wrap: anywhere;
  }
  .past .name {
    color: var(--text-soft);
  }
  .now .name {
    font-size: 1.3125rem;
  }
  .with {
    display: -webkit-box;
    -webkit-box-orient: vertical;
    -webkit-line-clamp: 3;
    line-clamp: 3;
    overflow: hidden;
    color: var(--text-soft);
    font: 500 0.875rem/1.3 var(--ui);
    overflow-wrap: anywhere;
  }
  .now .with {
    color: var(--on-now-soft);
  }
  .with b {
    color: var(--text);
    font: 600 0.9375rem/1.25 var(--dish);
  }
  .past .with b {
    color: var(--text-soft);
  }
  .now .with b {
    color: var(--on-now);
  }
  .add {
    color: var(--text-soft);
    font: 600 1.0625rem/1.2 var(--ui);
  }
  .now .add {
    color: inherit;
  }
  .also {
    margin-top: 2px;
    color: var(--text-soft);
    font: 500 0.8125rem/1.25 var(--ui);
  }
  .now .also {
    color: var(--on-now-soft);
  }
</style>
