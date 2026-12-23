<script lang="ts">
  import Dish from '#lib/tonight/Dish.svelte';
  import People from '#lib/tonight/People.svelte';
  import Sheet from '#lib/tonight/Sheet.svelte';
  import { capital, dishName, MEAL_NAME, scalable } from '../dinner';
  import { planner, slotName, type Slot } from '../planner.svelte';
  import { MEAL_TYPES } from '../state.svelte';
  import DayStrip from './DayStrip.svelte';

  // Everything you can change about one planned meal: what's on it, how many it's for, which day and which meal. With
  // more than one dish, the last three can be for one of them.

  interface Props {
    days: string[];
    today: string;
    onMoved: (date: string) => void;
  }

  let { days, today, onMoved }: Props = $props();

  // Kept while the sheet closes, so its contents don't vanish first.
  let slot = $state<Slot>({ date: '', meal: 'dinner' });
  $effect.pre(() => {
    if (planner.editing) slot = planner.editing;
  });
  const dishes = $derived(slot.date ? planner.at(slot) : []);

  /** The dish being changed on its own; null for the whole meal. */
  let picked = $state<number | null>(null);
  $effect.pre(() => {
    if (!planner.editing) picked = null;
  });
  const only = $derived.by(() => {
    const id = picked == null ? null : planner.idOf(picked);
    return dishes.some((d) => d.entryId === id) ? id : null;
  });
  const people = $derived(planner.people(slot, only));
  const own = $derived(scalable(dishes).find((d) => only == null || d.entryId === only)?.recipe?.servings);
  /** Dishes cooked for different numbers each say theirs. */
  const uneven = $derived(new Set(scalable(dishes).map((d) => planner.people(slot, d.entryId))).size > 1);
  const snackless = $derived(slot.date !== '' && slot.meal !== 'snack' && planner.at({ date: slot.date, meal: 'snack' }).length === 0);

  /** A whole meal trades places with what is there; one dish joins it. */
  function moveWords(date: string, there: string | null): string {
    const dish = dishes.find((d) => d.entryId === only);
    if (dish) return `Move ${dishName(dish)} to ${date}`;
    return `Move ${capital(MEAL_NAME[slot.meal])} to ${date}${there ? `, swap with ${there}` : ''}`;
  }

  function fill(what: Slot, side = false): void {
    planner.fill(what, side);
    planner.editing = null;
  }

  async function move(to: Slot): Promise<void> {
    if (to.date === slot.date && to.meal === slot.meal) return;
    const from = slot;
    const dish = only;
    planner.editing = null;
    await planner.move(from, to, { only: dish });
    onMoved(to.date);
  }
</script>

{#snippet face(dish: (typeof dishes)[number])}
  <span class="pic">
    <Dish name={dishName(dish)} imagePath={dish.recipe?.imagePath ?? null} seed={dish.recipe?.recipeId ?? 0} plain={!dish.recipe} thumb />
  </span>
  <span class="name">
    {dishName(dish)}
    {#if uneven && planner.people(slot, dish.entryId)}<i>For {planner.people(slot, dish.entryId)}</i>{/if}
    {#if dish.notes}<i>{dish.notes}</i>{/if}
  </span>
{/snippet}

<Sheet
  open={planner.editing != null}
  name="meal"
  title={slot.date === today && slot.meal === 'dinner' ? 'Tonight’s dinner' : slot.date ? slotName(slot) : ''}
  onClose={() => (planner.editing = null)}
>
  <ul>
    {#each dishes as dish (dish.entryId)}
      <li>
        {#if dish.recipe}
          <button type="button" class="dish" aria-label="Open {dishName(dish)}" onclick={() => planner.openRecipe(dish)}>{@render face(dish)}</button>
        {:else}
          <div class="dish">{@render face(dish)}</div>
        {/if}
        <button type="button" class="b-text" aria-label="Remove {dishName(dish)}" onclick={() => planner.remove(dish)}>Remove</button>
      </li>
    {/each}
  </ul>
  <div class="more">
    <button type="button" class="b-plain" onclick={() => fill(slot, true)}>{slot.meal === 'dinner' ? 'Add a side' : 'Add'}</button>
    {#if snackless}<button type="button" class="b-plain" onclick={() => fill({ date: slot.date, meal: 'snack' })}>Add a snack</button>{/if}
  </div>

  {#if dishes.length > 1}
    <div class="choices slides" role="group" aria-label="What to change">
      <button type="button" aria-pressed={only == null} onclick={() => (picked = null)}>Whole meal</button>
      {#each dishes as dish (dish.entryId)}
        <button type="button" aria-pressed={only === dish.entryId} onclick={() => (picked = dish.entryId)}>{dishName(dish)}</button>
      {/each}
    </div>
  {/if}

  {#if people != null}
    <div class="line">
      <h3>Cooking for {people}</h3>
      {#if own}<span>Serves {own}</span>{:else}<button type="button" class="b-text" onclick={() => planner.setPeople(slot, null, only)}>Reset</button>{/if}
    </div>
    <People value={people} onPick={(n) => planner.setPeople(slot, n, only)} />
  {/if}

  <div class="line"><h3>Move to</h3></div>
  <div class="days">
    <DayStrip {days} {today} selected={slot.date} meal={slot.meal} says={moveWords} onPick={(date) => move({ date, meal: slot.meal })} />
  </div>
  <div class="choices meals slides" role="group" aria-label="Move to">
    {#each MEAL_TYPES as meal (meal)}
      <button type="button" aria-pressed={meal === slot.meal} onclick={() => move({ date: slot.date, meal })}>{capital(MEAL_NAME[meal])}</button>
    {/each}
  </div>
</Sheet>

<style>
  ul {
    list-style: none;
    margin: 0;
    padding: 0;
  }
  li {
    display: flex;
    align-items: center;
    gap: 14px;
    padding: 6px 0;
  }
  .dish {
    flex: 1;
    display: grid;
    grid-template-columns: 52px minmax(0, 1fr);
    align-items: center;
    gap: 14px;
    min-width: 0;
    padding: 0;
    border: 0;
    background: none;
    color: inherit;
    text-align: left;
  }
  button.dish {
    cursor: pointer;
  }
  li .b-text,
  .line .b-text {
    margin-right: -10px;
    color: var(--text-soft);
    font-weight: 500;
  }
  .pic {
    height: 52px;
    border-radius: 6px;
    overflow: hidden;
  }
  .name {
    font: 600 1.125rem/1.2 var(--dish);
    overflow-wrap: anywhere;
  }
  .name i {
    display: block;
    margin-top: 3px;
    font: 500 0.9375rem/1.3 var(--ui);
    color: var(--text-soft);
  }
  .more {
    display: flex;
    flex-wrap: wrap;
    gap: 8px;
    margin-top: 6px;
  }
  .line {
    display: flex;
    align-items: baseline;
    justify-content: space-between;
    margin: 24px 0 8px;
    color: var(--text-soft);
    font-size: 0.9375rem;
  }
  h3 {
    margin: 0;
    font: 650 1.0625rem/1.2 var(--ui);
    color: var(--text);
  }
  .days {
    margin: 0 -8px;
  }
  .choices {
    margin: 20px -20px 0;
    padding: 0 20px;
  }
  .choices + .line {
    margin-top: 16px;
  }
  .meals {
    margin: 10px 0 0;
    padding: 0;
  }
  .meals button {
    flex: 1;
    padding: 0 6px;
  }
</style>
