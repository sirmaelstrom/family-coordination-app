<script lang="ts">
  // The day on one page: tonight's dinner, the chores that are due and what is still to buy, side by side on a wide
  // screen, then the dinners after tonight's. Every part opens the page it is about; the one thing
  // answered here is whether a very old chore is still needed.
  import { untrack } from 'svelte';
  import { MediaQuery } from 'svelte/reactivity';
  import { resolve } from '$app/paths';
  import type { MealPlanEntryDto } from '#lib/meal-plan/lib/types.ts';
  import type { MealType, ShellContext } from './lib/types';
  import { dashboardStore as store } from './lib/dashboardStore.svelte';
  import OldChores from './lib/components/OldChores.svelte';
  import { DINNERS_AHEAD, kitchen } from './lib/kitchen.svelte';
  import { addDays, dayLong, monthDay, weekdayLong, weekdayShort } from '#lib/meal-plan/lib/dates.ts';
  import { TodayClock } from '#lib/meal-plan/lib/today.svelte.ts';
  import { cookbook } from '#lib/meal-plan/lib/cookbook.svelte.ts';
  import { capital, cookingFor, dishesOf, dishName, mainDish, scalable } from '#lib/meal-plan/lib/dinner.ts';
  import { byAisle, walkOrder } from '#lib/shopping-list/lib/aisles.ts';
  import { startLiveness, type LivenessHandle } from '#lib/liveness.ts';
  import { showToast } from '#lib/shared/toast-store.svelte.ts';
  import UserAvatar from '#lib/shared/UserAvatar.svelte';
  import PageHead from '#lib/shell/PageHead.svelte';
  import Dish from '#lib/tonight/Dish.svelte';
  import { flight, known } from '#lib/tonight/morph.svelte.ts';
  import { typeset } from '#lib/tonight/type.ts';

  let { ctx }: { ctx: ShellContext } = $props();

  const clock = new TodayClock();
  let today = $derived(clock.value);

  async function load(): Promise<void> {
    await Promise.all([store.load(), kitchen.load(clock.value)]);
  }

  /**
   * Background refresh: keep the last good page and say so quietly when it fails. The one small dashboard
   * request says whether anything moved; the rest is read again only then, or every third time, since
   * a change of name or photo doesn't move a count.
   */
  let ticks = 0;
  async function reconcile(): Promise<void> {
    const hadData = store.data !== null;
    const before = JSON.stringify(store.data);
    await store.load();
    if (JSON.stringify(store.data) !== before || ++ticks % 3 === 0) await kitchen.load(clock.value);
    if (store.error && hadData) {
      showToast({ message: 'Could not refresh — showing the last update.', kind: 'error' });
    }
  }

  $effect(() => {
    let liveness: LivenessHandle | null = null;
    let stopClock: (() => void) | null = null;
    // Once, on mount: load() reads and rewrites the store, so a tracked body would re-run forever.
    untrack(() => {
      store.init(ctx);
      stopClock = clock.start();
      void load();
      liveness = startLiveness(() => {
        clock.sync();
        void reconcile();
      });
    });
    return () => {
      stopClock?.();
      liveness?.stop();
    };
  });

  /** Rows with a small picture on a phone, tiles where there is width for them. */
  const small = new MediaQuery('max-width: 639.98px');

  // ── Meals ─────────────────────────────────────────────────────────────────
  const at = (date: string, meal: MealType): MealPlanEntryDto[] =>
    dishesOf((kitchen.meals ?? []).filter((e) => e.date === date && e.mealType === meal));
  const dinner = $derived(at(today, 'dinner'));
  const main = $derived(dinner[0]);
  const people = $derived.by(() => {
    const lead = mainDish(scalable(dinner));
    return lead && cookingFor(lead);
  });
  /** Names came with the counts, so they stand in when the plan itself can't be read. */
  const named = (meal: MealType): string => {
    const names = kitchen.meals
      ? at(today, meal).map(dishName)
      : (store.data?.todaysMeals ?? []).filter((m) => m.mealType === meal).map((m) => m.displayName);
    return names.join(', ');
  };
  const others = $derived((['breakfast', 'lunch', 'snack'] as const).map((meal) => ({ meal, names: named(meal) })).filter((m) => m.names));
  let alsoWidth = $state(0);
  const ahead = $derived(
    kitchen.meals
      ? Array.from({ length: DINNERS_AHEAD }, (_, i) => addDays(today, i + 1)).map((date) => ({ date, dish: at(date, 'dinner')[0] ?? null }))
      : [],
  );

  $effect(() => {
    if (main?.recipe && !main.recipe.imagePath) cookbook.fetchContents([main.recipe.recipeId]);
  });

  const recipeHref = (e: MealPlanEntryDto): string => {
    const n = cookingFor(e);
    return resolve('/recipes/[id]', { id: String(e.recipe!.recipeId) }) + (n ? `?for=${n}` : '');
  };
  function toRecipe(e: MealPlanEntryDto, cook = false): void {
    known.set(e.recipe!.recipeId, { name: e.recipe!.name, imagePath: e.recipe!.imagePath });
    flight.recipeId = null;
    flight.cook = cook;
  }
  const planHref = (date: string): string => `${resolve('/meal-plan')}?view=day&date=${date}`;

  // ── Shopping ──────────────────────────────────────────────────────────────
  const toBuy = $derived(
    byAisle(kitchen.topList?.items ?? [], walkOrder([]))
      .filter((a) => a.left > 0)
      .map((a) => ({ name: a.name, items: a.items.filter((i) => !i.isChecked).map((i) => i.name) })),
  );
  const left = $derived(kitchen.topList ? kitchen.topList.items.filter((i) => !i.isChecked).length : (store.data?.shopping.remaining ?? 0));
  const otherLists = $derived((kitchen.lists ?? []).filter((l) => l.id !== kitchen.topList?.id && l.uncheckedCount > 0));

  // ── Chores ────────────────────────────────────────────────────────────────
  const CHORES_SHOWN = 7;
  const due = $derived(
    (kitchen.chores?.chores ?? [])
      .filter((c) => !c.isSnoozed && (c.dueState === 'overdue' || c.dueState === 'dueToday'))
      .toSorted((a, b) => Number(b.dueState === 'overdue') - Number(a.dueState === 'overdue')),
  );
  /** The chores listed by name come from their own read, so they follow an answer too. */
  async function answer(saved: Promise<boolean>): Promise<boolean> {
    const ok = await saved;
    void kitchen.load(clock.value);
    return ok;
  }
  const holder = (id: number | null) => (id == null ? null : (kitchen.chores?.members.find((m) => m.userId === id) ?? null));
</script>

<div class="today">
  <PageHead title={weekdayLong(today)} note={monthDay(today)} />

  {#if store.loading && !store.data}
    <p class="waiting">Loading…</p>
  {:else if store.error && !store.data}
    <div class="problem" role="alert">
      <span>Could not load Today. Try again.</span>
      <button type="button" class="b-text" onclick={() => void load()}>Retry</button>
    </div>
  {:else if store.data}
    <div class="now-and-due" class:undecided={!main}>
      <section class="tonight on-now" aria-label="Tonight’s dinner">
        {#if main}
          <div class="picture">
            <Dish
              name={dishName(main)}
              imagePath={main.recipe?.imagePath ?? null}
              seed={main.recipe?.recipeId ?? 0}
              contents={main.recipe ? cookbook.contents(main.recipe.recipeId) : []}
              plain={!main.recipe}
              inset={20}
            />
          </div>
          <div class="panel">
            <p class="when">Tonight’s dinner</p>
            <h2 class:sr-only={!main.recipe?.imagePath}>
              {#if main.recipe}<a href={recipeHref(main)} onclick={() => toRecipe(main)}>{typeset(dishName(main))}</a>{:else}{typeset(dishName(main))}{/if}
            </h2>
            {#if dinner.length > 1}<p class="side">{dinner.slice(1).map((d) => typeset(dishName(d))).join(', ')}</p>{/if}
            {#each dinner.filter((d) => d.notes) as d (d.entryId)}<p class="note">{d.notes}</p>{/each}
            {#if people != null}<p>Cooking for&nbsp;{people}</p>{/if}
            {#if main.recipe}<a class="b-now" href={recipeHref(main)} onclick={() => toRecipe(main, true)}>Start cooking</a>{/if}
          </div>
        {:else if kitchen.meals || !named('dinner')}
          <div class="panel none">
            <h2>No dinner planned for tonight.</h2>
            <a class="b-now" href={planHref(today)}>Add dinner</a>
          </div>
        {:else}
          <div class="panel">
            <p class="when">Tonight’s dinner</p>
            <h2>{named('dinner')}</h2>
          </div>
        {/if}
      </section>

      {#if others.length}
        <ul class="others" bind:clientWidth={alsoWidth}>
          {#each others as { meal, names } (meal)}
            <li>
              <a href={planHref(today)}><small>{capital(meal)}</small><b>{typeset(names, alsoWidth ? (alsoWidth / others.length - 46) / 16 : undefined)}</b></a>
            </li>
          {/each}
        </ul>
      {/if}

      <section class="part chores">
        <h2><a href={resolve('/chores')}>Chores due</a> {#if store.choreAttention}<small>{store.choreAttention}</small>{/if}</h2>
        {#if store.data.chores.activeTotal === 0}
          <p class="quiet">No chores set up yet. <a href={resolve('/chores')}>Set up the chore board</a></p>
        {:else if store.choreAttention === 0}
          <p class="quiet">No chores due today.</p>
        {:else if kitchen.chores == null}
          <p class="quiet">
            {[store.data.chores.overdue && `${store.data.chores.overdue} overdue`, store.data.chores.dueToday && `${store.data.chores.dueToday} due today`]
              .filter(Boolean)
              .join(', ')}
          </p>
        {:else}
          <ul>
            {#each due.slice(0, CHORES_SHOWN) as c (c.id)}
              {@const who = holder(c.assigneeUserId)}
              <li>
                <a class="chore" href={resolve('/chores')}>
                  <span class="icon" aria-hidden="true">{c.icon || '•'}</span>
                  <b>{c.name}</b>
                  {#if who}<UserAvatar name={who.displayName} initials={who.initials} pictureUrl={who.pictureUrl} size={26} />{/if}
                  <small class:late={c.dueState === 'overdue'}>{c.dueState === 'overdue' ? 'Overdue' : 'Due today'}</small>
                </a>
              </li>
            {/each}
          </ul>
          {#if due.length > CHORES_SHOWN}<a class="more" href={resolve('/chores')}>See {due.length - CHORES_SHOWN} more</a>{/if}
        {/if}
        <OldChores chores={store.data.oldChores} today={store.data.today} onKeep={(c) => answer(store.keepOldChore(c))} onDelete={(c) => answer(store.deleteOldChore(c))} />
      </section>

      <section class="part buy">
        <h2>
          <a href={resolve('/shopping-list')}>Still to buy</a>
          {#if left}<small>{left}</small>{/if}
        </h2>
        {#if left === 0}
          <p class="quiet">{otherLists.length && kitchen.topList ? `Nothing left on ${kitchen.topList.name}.` : 'Nothing left to buy.'}</p>
        {:else if toBuy.length}
          <a class="aisles" href={resolve('/shopping-list')}>
            {#each toBuy as aisle (aisle.name)}
              <span><b>{aisle.name}</b> {aisle.items.join(', ')}</span>
            {/each}
          </a>
        {/if}
        {#if otherLists.length}
          <ul class="lists">
            {#each otherLists as l (l.id)}
              <li>
                <a href={resolve('/shopping-list/[listId]', { listId: String(l.id) })}><b>{l.name}</b> <small>{l.uncheckedCount} left</small></a>
              </li>
            {/each}
          </ul>
        {/if}
      </section>
    </div>

    {#if ahead.length}
      <section class="ahead">
        <h2><a href={resolve('/meal-plan')}>Upcoming dinners</a></h2>
        <ol>
          {#each ahead as { date, dish } (date)}
            <li>
              <a href={planHref(date)} class:photo={dish?.recipe?.imagePath} aria-label="{dayLong(date)}: {dish ? dishName(dish) : 'Add dinner'}">
                <small>{weekdayShort(date)}</small>
                <span class="thumb" class:gap={!dish}>
                  {#if dish}
                    <Dish
                      name={dishName(dish)}
                      imagePath={dish.recipe?.imagePath ?? null}
                      seed={dish.recipe?.recipeId ?? 0}
                      plain={!dish.recipe}
                      thumb={small.current}
                      tile
                      inset={14}
                    />
                  {:else}
                    <svg viewBox="0 0 20 20" aria-hidden="true"><path d="M4 10h12M10 4v12" /></svg>
                  {/if}
                </span>
                <b class:none={!dish}>{dish ? typeset(dishName(dish)) : 'Add dinner'}</b>
              </a>
            </li>
          {/each}
        </ol>
      </section>
    {/if}
  {/if}
</div>

<style>
  .today {
    padding: 0 16px 20px;
  }
  a:not(.b-now) {
    color: inherit;
    text-decoration: none;
  }
  ul,
  ol {
    list-style: none;
    margin: 0;
    padding: 0;
  }
  p {
    margin: 0;
  }
  small {
    font: 500 0.9375rem/1.2 var(--ui);
    color: var(--text-soft);
  }

  /* Tonight */
  .tonight {
    display: flex;
    flex-direction: column;
    margin: 0 -16px;
    background: var(--now);
    color: var(--on-now);
  }
  .picture {
    height: 210px;
    min-height: 0;
  }
  .panel {
    display: grid;
    justify-items: start;
    gap: 5px;
    padding: 14px 16px 18px;
    line-height: 1.35;
  }
  .panel h2 {
    margin: 0;
    font-size: 1.75rem;
    line-height: 1.08;
    letter-spacing: -0.018em;
    overflow-wrap: anywhere;
  }
  .when,
  .note {
    color: var(--on-now-soft);
  }
  .side {
    margin-top: 3px;
    font: 600 1.125rem/1.25 var(--dish);
  }
  .note {
    padding-left: 10px;
    box-shadow: inset 2px 0 0 currentColor;
  }
  .panel .b-now {
    margin-top: 10px;
    min-width: 176px;
  }
  .none {
    padding-top: 28px;
    padding-bottom: 28px;
  }
  .others {
    display: flex;
    gap: 3px;
    margin: 3px -16px 0;
  }
  .others li {
    flex: 1;
    min-width: 0;
  }
  .others a {
    display: grid;
    align-content: start;
    gap: 2px;
    height: 100%;
    min-height: 58px;
    padding: 11px 16px 10px;
    background: var(--paper);
  }
  .others b {
    font: 600 1rem/1.2 var(--dish);
    overflow-wrap: anywhere;
  }

  /* Due and to buy */
  .part,
  .ahead {
    margin-top: 22px;
  }
  .part h2,
  .ahead h2 {
    display: flex;
    align-items: baseline;
    gap: 10px;
    margin: 0;
    font-size: 1.25rem;
    line-height: 1.2;
  }
  .part h2 a,
  .ahead h2 a {
    display: inline-flex;
    align-items: center;
    min-height: 44px;
  }
  .part h2 small {
    font-size: 1.0625rem;
    font-weight: 600;
    letter-spacing: 0;
  }
  .part li + li,
  .lists {
    border-top: 1px solid var(--line);
  }
  .chore,
  .lists a {
    display: flex;
    align-items: center;
    gap: 12px;
    min-height: 48px;
  }
  .chore b,
  .lists b {
    flex: 1;
    min-width: 0;
    font: 500 1.0625rem/1.25 var(--ui);
    overflow-wrap: anywhere;
  }
  .icon {
    width: 26px;
    text-align: center;
    font-size: 1.25rem;
    line-height: 1;
  }
  small.late {
    color: var(--danger);
  }
  .quiet {
    padding: 4px 0;
    color: var(--text-soft);
    line-height: 1.5;
  }
  .quiet a,
  .more {
    color: var(--color-primary);
    text-decoration: underline;
    text-underline-offset: 3px;
  }
  .more {
    display: inline-flex;
    align-items: center;
    min-height: 44px;
  }
  .aisles {
    display: grid;
    gap: 7px;
    padding: 2px 0 14px;
    line-height: 1.4;
    color: var(--text-soft);
  }
  .aisles b {
    font-weight: 650;
    color: var(--text);
  }
  .aisles span {
    display: -webkit-box;
    -webkit-box-orient: vertical;
    -webkit-line-clamp: 1;
    line-clamp: 1;
    overflow: hidden;
  }

  /* After tonight */
  .ahead li a {
    display: grid;
    grid-template: 'thumb day' auto 'thumb name' auto / 64px minmax(0, 1fr);
    align-content: center;
    gap: 2px 14px;
    padding: 4px 0;
  }
  .ahead small {
    grid-area: day;
    align-self: end;
  }
  .thumb {
    --light: var(--after);
    grid-area: thumb;
    display: grid;
    height: 64px;
    border-radius: 6px;
    overflow: hidden;
  }
  .gap {
    place-items: center;
    color: var(--text-soft);
    box-shadow: inset 0 0 0 1.5px var(--color-line-strong);
  }
  .gap svg {
    width: 20px;
    height: 20px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2;
    stroke-linecap: round;
  }
  .ahead b {
    grid-area: name;
    font: 600 1.0625rem/1.2 var(--dish);
    overflow-wrap: anywhere;
  }
  .ahead b.none {
    padding: 0;
    font: 500 1.0625rem/1.2 var(--ui);
    color: var(--text-soft);
  }

  @media (min-width: 640px) {
    .ahead ol {
      display: grid;
      grid-template-columns: repeat(5, minmax(0, 1fr));
      gap: 6px;
    }
    .ahead li a {
      display: flex;
      flex-direction: column;
      align-items: stretch;
      gap: 0;
      height: 168px;
      padding: 0;
    }
    .ahead small {
      align-self: start;
      padding-bottom: 6px;
    }
    .thumb {
      flex: 1;
      height: auto;
      min-height: 0;
      border-radius: 0;
    }
    /* With no photo the card itself is the name. */
    .ahead a:not(.photo) b {
      position: absolute;
      clip-path: inset(50%);
    }
    .ahead b {
      flex: none;
      padding: 8px 14px 10px;
      font-size: 1rem;
      background: var(--paper);
    }
  }
  @media (min-width: 640px) and (max-width: 959.98px) {
    .now-and-due {
      display: grid;
      grid-template-columns: 1fr 1fr;
      column-gap: 28px;
    }
    .tonight,
    .others {
      grid-column: 1 / -1;
    }
    .tonight {
      flex-direction: row;
    }
    .picture {
      flex: 1.2;
      height: auto;
      min-height: 280px;
    }
    .panel {
      flex: 1;
      align-content: center;
      padding: 24px;
    }
  }
  @media (min-width: 960px) {
    .today {
      display: flex;
      flex-direction: column;
      min-height: calc(100dvh - var(--shell-appbar-height));
      padding: 6px 24px 24px;
    }
    .now-and-due {
      flex: 1;
      display: grid;
      grid-template-columns: minmax(0, 1.25fr) minmax(0, 1fr) minmax(0, 1fr);
      grid-template-rows: minmax(400px, 1fr) auto;
      column-gap: 32px;
    }
    .undecided {
      grid-template-rows: auto auto 1fr;
    }
    .tonight {
      grid-area: 1 / 1;
      margin: 0;
    }
    .picture {
      flex: 1;
      height: auto;
    }
    .panel {
      padding: 16px 20px 20px;
    }
    .panel h2 {
      font-size: 2.125rem;
    }
    .others {
      grid-area: 2 / 1;
      margin: 6px 0 0;
      gap: 6px;
    }
    .others a {
      padding: 11px 20px 10px;
    }
    .part {
      grid-row: 1 / -1;
      margin: 0;
    }
    .part h2 {
      margin-bottom: 4px;
      padding-bottom: 2px;
      box-shadow: 0 2px 0 var(--color-line-strong);
    }
    .aisles {
      gap: 5px;
      padding-top: 10px;
    }
    .aisles span {
      -webkit-line-clamp: 2;
      line-clamp: 2;
    }
    .ahead {
      flex: none;
      margin-top: 16px;
    }
    @media (hover: hover) {
      .chore:hover b,
      .lists a:hover b,
      .ahead a:hover b,
      h2 a:hover {
        text-decoration: underline;
        text-underline-offset: 3px;
      }
    }
  }
</style>
