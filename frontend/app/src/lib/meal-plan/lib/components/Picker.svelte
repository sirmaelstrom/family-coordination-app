<script lang="ts">
  import { onDestroy, tick, untrack } from 'svelte';
  import { ApiError, quickCreateRecipe } from '../api';
  import { AttemptTracker } from '#lib/data/addRequest.ts';
  import { byIngredient } from '../by-ingredient.svelte';
  import { cookbook } from '../cookbook.svelte';
  import { weekdayShort } from '../dates';
  import { dishName } from '../dinner';
  import { planner, slotName, type Pick } from '../planner.svelte';
  import { dropSecondTap } from '#lib/shared/tap.ts';
  import { showToast } from '#lib/shared/toast-store.svelte.ts';
  import Dish from '#lib/tonight/Dish.svelte';
  import Sheet from '#lib/tonight/Sheet.svelte';
  import { mealPlanStore as store } from '../state.svelte';
  import type { RecipeListItemDto } from '#lib/recipes/lib/types.ts';
  import type { MealType, RecipeType } from '#lib/api/recipeType.ts';
  import DayStrip from './DayStrip.svelte';

  // Filling the plan. One tap on a picture puts it on the night at the top and moves on to the next empty one, so
  // five dinners are five taps. The pictures hold still while you do it: nothing re-sorts under the finger.

  interface Props {
    days: string[];
    today: string;
    onClose: () => void;
  }

  let { days, today, onClose }: Props = $props();

  const slot = $derived(planner.picking);
  let text = $state('');
  /** Goes with the next thing added; null while the field is closed. */
  let note = $state<string | null>(null);
  let busy = $state(false);
  const createAttempt = new AttemptTracker();
  /** The last favourite in view before the row is moved; those after it load as they come. */
  const inRow = window.matchMedia('(min-width: 960px)').matches ? 5 : 2;
  let shown = $state.raw<{ favorites: RecipeListItemDto[]; others: RecipeListItemDto[] }>({ favorites: [], others: [] });
  /** The recipes have been read, and are what `shown` holds. */
  let filled = $state(false);

  // The order is set when the picker opens, or when it turns from dinners to sides; and once more if the recipes were
  // still being read then. That leaves what has been typed alone.
  const session = $derived(slot ? `${slot.meal}:${slot.side}` : '');
  $effect.pre(() => {
    if (!session || !cookbook.ready) return;
    untrack(() => slot && (shown = planner.ideas(slot, slot.side)));
    filled = true;
  });
  $effect.pre(() => {
    // Opening, closing or turning to another meal starts clean, and so does the next new recipe: its request id
    // lasts only while the picker is open on the words it was sent with.
    void session;
    untrack(() => createAttempt.reset());
    if (!session) return;
    text = '';
    note = null;
  });

  const query = $derived(text.trim());
  const found = $derived.by(() => {
    if (!query) return null;
    const words = query.toLowerCase().split(/\s+/);
    const hit = (r: RecipeListItemDto): boolean => words.every((w) => r.name.toLowerCase().includes(w));
    const all = [...shown.favorites, ...shown.others];
    return { named: all.filter(hit), rest: all.filter((r) => !hit(r)) };
  });
  $effect(() => {
    const [typed, rest] = session && found ? [query, found.rest] : ['', []];
    untrack(() => void byIngredient.look(typed, rest));
  });
  onDestroy(() => void byIngredient.look('', []));

  /** Enter was pressed on these words for this meal, and what they find is not known yet. Anything else ends the wait. */
  let entered = $state<string | null>(null);
  const asked = $derived(session && query ? `${session} ${slot?.date} ${query}` : null);
  $effect(() => {
    if (entered === null) return;
    if (entered !== asked) entered = null;
    else if ((filled || (cookbook.error && !cookbook.loading)) && (found?.named.length || !byIngredient.looking)) untrack(enter);
  });

  /** Which nights this week already have a recipe. */
  const planned = $derived.by(() => {
    const on = new Map<number, string[]>();
    for (const e of store.board?.entries ?? []) {
      if (e.recipe) on.set(e.recipe.recipeId, [...(on.get(e.recipe.recipeId) ?? []), weekdayShort(e.date)]);
    }
    return on;
  });

  async function add(pick: Pick): Promise<void> {
    entered = null;
    const night = slot?.date;
    const typed = { text, note };
    const saved = planner.add({ ...pick, notes: note?.trim() || null }, today);
    const moved = slot?.date !== night;
    if (moved) {
      text = '';
      note = null;
    }
    if (await saved) {
      // Already cleared if it moved on: the same words since then are for the next night.
      if (!moved && text === typed.text && note === typed.note) {
        text = '';
        note = null;
      }
      return;
    }
    // It did not save. Back on its night, with the words, unless something else has been typed since.
    await tick();
    if (slot?.date === night && !text && !note) ({ text, note } = typed);
  }

  /** A recipe started from here is for the meal it is started from. */
  const typeFor = (s: { meal: MealType; side: boolean }): RecipeType =>
    s.side ? 'side' : s.meal === 'breakfast' || s.meal === 'snack' ? s.meal : 'main';

  async function addNewRecipe(): Promise<void> {
    const on = slot;
    if (busy || !on) return;
    busy = true;
    entered = null;
    const typed = { text, note };
    try {
      const req = { name: query, recipeType: typeFor(on) };
      const requestId = createAttempt.idFor(req);
      const made = await quickCreateRecipe({ ...req, requestId });
      createAttempt.reset();
      const pick = { recipeId: made.recipeId, recipe: made };
      if (slot?.date === on.date && slot.meal === on.meal) void add(pick);
      else {
        // The picker was closed or turned to another night meanwhile: it goes where it was asked for.
        void planner.put(on, { ...pick, notes: typed.note?.trim() || null });
        if (text === typed.text) text = '';
        if (note === typed.note) note = null;
      }
      void cookbook.loadRecipes().catch(() => {}); // the new one shows after the next read
    } catch (e) {
      if (e instanceof ApiError && e.isConflict) {
        createAttempt.reset();
        showToast({ message: e.message, kind: 'error' });
      } else {
        showToast({ message: 'Something went wrong. Please try again.', kind: 'error' });
      }
    }
    busy = false;
  }

  /** The one dish by that name, else a meal of their own, unless it turns out to be in a dish. */
  function enter(): void {
    entered = null;
    if (found?.named.length === 1) void add({ recipeId: found.named[0].recipeId });
    else if (!found?.named.length && !byIngredient.matches.length) void add({ customMealName: query });
  }

  function onEnter(e: SubmitEvent): void {
    e.preventDefault();
    entered = asked;
  }
</script>

{#snippet tile(r: RecipeListItemDto, lazy: boolean, ingredient?: string)}
  {@const on = planned.get(r.recipeId)}
  <button
    type="button"
    class="tile"
    aria-label={ingredient ? `Add ${r.name}. Matching ingredient: ${ingredient}.` : `Add ${r.name}`}
    onclick={() => add({ recipeId: r.recipeId })}
  >
    <span class="pic" class:card={!r.imagePath}>
      <Dish name={r.name} imagePath={r.imagePath} seed={r.recipeId} contents={on ? [] : r.ingredientPreview} tile {lazy} />
      {#if on}<span class="on">{on.join(', ')}</span>{/if}
    </span>
    {#if r.imagePath}<span class="name">{r.name}</span>{/if}
    {#if ingredient}<span class="ingredient">{ingredient}</span>{/if}
  </button>
{/snippet}

<Sheet
  open={slot != null}
  name="picker"
  title={slot ? (slot.date === today && slot.meal === 'dinner' ? 'Tonight’s dinner' : slotName(slot)) : ''}
  full
  {onClose}
>
  {#if slot}
    <div class="picker">
      <div class="nights">
        <DayStrip {days} {today} selected={slot.date} meal={slot.meal} onPick={(date) => planner.fill({ date, meal: slot.meal }, slot.side)} />
      </div>

      <div class="dishes" onclickcapture={dropSecondTap} role="presentation">
        {#if found}
          <div class="typed">
            <button type="button" class="b-plain" onclick={() => add({ customMealName: query })}>Add “{query}”</button>
            <button type="button" class="b-plain" onclick={addNewRecipe}>New recipe “{query}”</button>
          </div>
          {#if found.named.length}
            <div class="grid">{#each found.named as r (r.recipeId)}{@render tile(r, true)}{/each}</div>
          {/if}
          {#if byIngredient.matches.length}
            <h3>By ingredient</h3>
            <div class="grid">
              {#each byIngredient.matches as m (m.recipe.recipeId)}{@render tile(m.recipe, true, m.ingredient)}{/each}
            </div>
          {/if}
          {#if byIngredient.failed}
            <p role="alert">Couldn't load recipes right now.</p>
          {:else if !found.named.length && !byIngredient.matches.length && !byIngredient.looking}
            <p>No recipes match “{query}”. Try a shorter search.</p>
          {/if}
        {:else if cookbook.error}
          <p role="alert">{cookbook.error} <button type="button" class="b-text" onclick={() => cookbook.load(store.weekStart)}>Retry</button></p>
        {:else if cookbook.ready && cookbook.recipes.length === 0}
          <p><b>No recipes yet</b><br />Add a family favorite by hand or paste a link from the web.</p>
        {:else}
          {#if shown.favorites.length}
            <h3>Favorites</h3>
            <div class="row">{#each shown.favorites as r, i (r.recipeId)}{@render tile(r, i > inRow)}{/each}</div>
            <h3>Recipes</h3>
          {/if}
          <div class="grid">{#each shown.others as r (r.recipeId)}{@render tile(r, true)}{/each}</div>
        {/if}
      </div>
    </div>
  {/if}

  {#snippet footer()}
    <div class="said" aria-live="polite">
      {#if planner.added?.next}
        <span>Added {dishName(planner.added.entry)}. Next up is {slotName(planner.added.next)}.</span>
        <button type="button" class="b-text" onclick={() => planner.undoAdded()}>Undo</button>
      {/if}
    </div>
    <form onsubmit={onEnter}>
      {#if note !== null}
        <!-- svelte-ignore a11y_autofocus -->
        <input
          type="text"
          bind:value={note}
          placeholder="Notes (optional)"
          aria-label="Notes (optional)"
          autocomplete="off"
          enterkeyhint="done"
          autofocus
          onkeydown={(e) => {
            if (e.key !== 'Enter') return;
            e.preventDefault(); // the note is typed; what it goes with is still to be picked
            e.currentTarget.blur();
          }}
        />
      {/if}
      <input
        type="search"
        bind:value={text}
        placeholder="Search or type a meal"
        aria-label="Search or type a meal"
        autocomplete="off"
        enterkeyhint="search"
      />
      <button type="button" class="b-plain" aria-label="Notes (optional)" title="Notes (optional)" aria-pressed={note !== null} onclick={() => (note = note === null ? '' : null)}>
        Notes
      </button>
    </form>
  {/snippet}
</Sheet>

<style>
  .picker {
    display: flex;
    flex-direction: column;
    height: 100%;
  }
  .nights {
    flex: none;
    padding: 6px 4px 8px;
  }
  .dishes {
    --light: var(--choice);
    flex: 1;
    min-height: 0;
    overflow-y: auto;
    overscroll-behavior: contain;
    padding: 0 16px 16px;
  }
  h3 {
    margin: 10px 0 8px;
    font: 650 1.0625rem/1.2 var(--ui);
  }
  .row {
    display: flex;
    gap: 6px;
    margin: 0 -16px 18px;
    padding: 0 16px 6px;
    overflow-x: auto;
    scroll-snap-type: x proximity;
    scroll-padding: 16px;
    scrollbar-width: none;
  }
  .row .tile {
    flex: none;
    width: 160px;
    scroll-snap-align: start;
  }
  .row .pic {
    height: 168px;
  }
  .grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(150px, 1fr));
    gap: 14px 6px;
  }
  .tile {
    display: flex;
    flex-direction: column;
    min-width: 0;
    padding: 0;
    border: 0;
    background: none;
    color: inherit;
    text-align: left;
    cursor: pointer;
    touch-action: manipulation;
  }
  .tile:active .pic {
    transform: scale(0.975);
  }
  .pic {
    position: relative;
    display: block;
    height: 132px;
    flex: none;
    transition: transform var(--quick);
  }
  .tile .card {
    flex: 1 0 132px;
    height: auto;
  }
  .name {
    margin: 8px 4px 0 0;
    font: 600 1.0625rem/1.18 var(--dish);
    letter-spacing: -0.005em;
    text-wrap: balance;
  }
  .ingredient {
    margin: 4px 4px 0 0;
    color: var(--text-soft);
    font: 500 0.875rem/1.25 var(--ui);
    overflow-wrap: anywhere;
  }
  .grid + h3 {
    margin-top: 26px;
  }
  .on {
    position: absolute;
    right: 0;
    bottom: 0;
    padding: 5px 8px;
    background: var(--now);
    color: var(--on-now);
    font: 600 0.8125rem/1.1 var(--ui);
  }
  .typed {
    display: flex;
    flex-wrap: wrap;
    gap: 8px;
    margin: 10px 0 16px;
  }
  .typed button {
    max-width: 100%;
    overflow-wrap: anywhere;
  }
  p {
    margin: 20px 0;
    line-height: 1.45;
  }
  .said {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    min-height: 44px;
    font: 500 0.9375rem/1.3 var(--ui);
  }
  .said:empty,
  .said:not(:has(span)) {
    display: none;
  }
  .said .b-text {
    margin-right: -8px;
    text-decoration: underline;
    text-underline-offset: 3px;
  }
  form {
    display: grid;
    grid-template-columns: minmax(0, 1fr) auto;
    gap: 6px;
  }
  form input[type='text'] {
    grid-column: 1 / -1;
  }
  form button {
    padding: 0 14px;
  }
  form button[aria-pressed='true'] {
    background: var(--now);
    color: var(--on-now);
  }
  input {
    width: 100%;
    height: 52px;
    padding: 0 16px;
    border: 1.5px solid var(--color-line-strong);
    border-radius: 8px;
    background: var(--paper);
    color: var(--text);
    font: 500 1.0625rem/1 var(--ui);
  }
  input::placeholder {
    color: var(--text-soft);
  }
  input::-webkit-search-cancel-button {
    appearance: none;
    width: 22px;
    height: 22px;
    background: var(--text-soft);
    mask: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 22 22' fill='none' stroke='%23000' stroke-width='2.4' stroke-linecap='round'%3E%3Cpath d='m5 5 12 12M17 5 5 17'/%3E%3C/svg%3E") center / contain;
    cursor: pointer;
  }
  @media (min-width: 960px) {
    .nights {
      width: 560px;
      padding-left: 16px;
    }
    .dishes {
      padding: 0 24px 20px;
    }
    .row {
      display: grid;
      grid-auto-flow: column;
      grid-auto-columns: calc((100% - (var(--across) - 1) * 8px) / var(--across));
      gap: 8px;
      margin: 0 -24px 22px;
      padding: 0 24px 6px;
      scroll-padding: 24px;
      scrollbar-width: thin;
    }
    .row .tile {
      width: auto;
    }
    .row .pic {
      height: 230px;
    }
    .grid {
      grid-template-columns: repeat(var(--across), minmax(0, 1fr));
      gap: 18px 8px;
    }
    .pic {
      height: 150px;
    }
    /* A favorite is as wide as any other dish, however few there are. */
    .dishes {
      container-type: inline-size;
    }
    .row,
    .grid {
      --across: 4;
    }
    @container (min-width: 932px) {
      .row,
      .grid {
        --across: 5;
      }
    }
    @container (min-width: 1120px) {
      .row,
      .grid {
        --across: 6;
      }
    }
    @container (min-width: 1308px) {
      .row,
      .grid {
        --across: 7;
      }
    }
    @container (min-width: 1496px) {
      .row,
      .grid {
        --across: 8;
      }
    }
    @container (min-width: 1872px) {
      .row,
      .grid {
        --across: 10;
      }
    }
  }
</style>
