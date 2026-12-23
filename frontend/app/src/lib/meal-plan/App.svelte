<script lang="ts">
  import { untrack } from 'svelte';
  import { page } from '$app/state';
  import { goto } from '$app/navigation';
  import { resolve } from '$app/paths';
  import type { ShellContext } from './lib/types';
  import { mealPlanStore } from './lib/state.svelte';
  import { startLiveness, type LivenessHandle } from '#lib/liveness.ts';
  import { mondayOf, weekDays } from './lib/dates';
  import { TodayClock } from './lib/today.svelte';
  import {
    parsePlanLocation,
    planSearch,
    planWeek,
    boardIsForWeek,
    stepPlan,
    type PlanLocation,
    type PlanView,
  } from './lib/view';
  import { cookbook } from './lib/cookbook.svelte';
  import { planner } from './lib/planner.svelte';
  import { makeList } from './lib/make-list';
  import { rows, wall } from './lib/week-views';
  import { pulse } from '#lib/shell/pulse.svelte.ts';
  import PlanBar from './lib/components/PlanBar.svelte';
  import WeekDeck from './lib/components/WeekDeck.svelte';
  import DayStrip from './lib/components/DayStrip.svelte';
  import MealSheet from './lib/components/MealSheet.svelte';
  import Picker from './lib/components/Picker.svelte';

  // The weekly plan. The URL says where we are looking (lib/view.ts: `?view=day&date=…`), the store holds the week
  // that date is in, and everything drawn is that one week's payload. A phone shows one day, with its neighbours at
  // the edges and the week underneath, or the whole week as rows. A desktop shows the week with that day opened wide,
  // so there both views are one. What a person does to the plan is in lib/planner.svelte.ts.

  interface Props {
    ctx: ShellContext;
  }

  let { ctx }: Props = $props();

  const store = mealPlanStore;

  // Read synchronously (SPA, no SSR) so the first render already has the right view.
  const DESKTOP_QUERY = '(min-width: 960px)';
  let isDesktop = $state(window.matchMedia(DESKTOP_QUERY).matches);
  let mediaQuery: MediaQueryList | null = null;
  function syncMedia(): void {
    if (mediaQuery) isDesktop = mediaQuery.matches;
  }

  // ── Location (URL-owned) ──────────────────────────────────────────────────
  let defaultView = $derived<PlanView>(isDesktop ? 'week' : 'day');
  // Today is reactive (lib/today.svelte.ts): it moves at midnight and when the page wakes. The WEEK on screen never
  // moves by itself: a bare `/meal-plan` reads its day once per navigation (`clock.linkDay(page.url)`), and a URL
  // that names its date stays on that date. So nothing open can have its week change under it (design note
  // fca-175-no-switch-2026-11-20).
  const clock = new TodayClock();
  let loc = $derived(parsePlanLocation(page.url.searchParams, clock.linkDay(page.url), defaultView));
  /** True only when the URL's week, the store's week and the board in hand agree (the render gate). */
  let boardForWeek = $derived(boardIsForWeek(store.board, store.weekStart, planWeek(loc)));

  /** The day nearest the middle of the phone's deck while it is moving; the URL follows when it stops. */
  let near = $state<string | null>(null);
  const inView = $derived(near && mondayOf(near) === planWeek(loc) ? near : loc.date);

  /**
   * Go to a location. Switching view pushes history (Back returns to the week); stepping replaces it, so Back isn't
   * a day-by-day replay. A step keeps scroll and focus; a view switch resets, then gives focus back to the control
   * that had it.
   */
  async function go(next: PlanLocation, opts: { replace: boolean }): Promise<void> {
    const focused = document.activeElement;
    await goto(resolve('/meal-plan') + planSearch(next), {
      replace: opts.replace,
      reset: !opts.replace,
    });
    if (!opts.replace && focused instanceof HTMLElement && focused.isConnected) {
      focused.focus({ preventScroll: true });
    }
  }

  function show(date: string): void {
    if (date !== loc.date) void go({ view: loc.view, date }, { replace: true });
  }

  function jumpToToday(): void {
    clock.sync(); // the click is its own clock read, so the target can't lag the wall clock
    void go({ view: loc.view, date: clock.value }, { replace: true });
  }

  /** A week either way. Coming back to this week lands on today, not on the same weekday. */
  function stepWeek(dir: -1 | 1): void {
    const next = stepPlan({ view: 'week', date: loc.date }, dir).date;
    show(mondayOf(next) === mondayOf(clock.value) ? clock.value : mondayOf(next));
  }

  const meals = $derived(store.weekMealRows().filter((m) => m !== 'dinner'));
  const emptyWeek = $derived(boardForWeek && store.board?.entries.length === 0);

  let liveness: LivenessHandle | null = null;
  let stopClock: (() => void) | null = null;

  async function loadBoard(): Promise<void> {
    await store.loadBoard();
  }

  $effect(() => {
    // One-time mount setup. MUST run exactly once: `loadBoard()` synchronously reads state its own result rewrites,
    // so without untrack the effect would subscribe to what it updates and refetch for ever.
    untrack(() => {
      store.init(ctx);
      store.setRefresh(loadBoard);

      // The store outlives the route (module singleton): if it still holds another week from an
      // earlier visit, drop that board so the first paint is the loading state, not last visit's week.
      const monday = planWeek(loc);
      if (store.weekStart !== monday) {
        store.weekStart = monday;
        store.board = null;
      }

      mediaQuery = window.matchMedia(DESKTOP_QUERY);
      syncMedia();
      mediaQuery.addEventListener('change', syncMedia);

      void loadBoard();
      // Each tick also re-reads the day: a phone that slept through midnight ran no timer, and the tick on re-show
      // is the first code to run when it wakes.
      stopClock = clock.start();
      liveness = startLiveness(() => {
        clock.sync();
        void store.reconcile();
      });
    });

    return () => {
      stopClock?.();
      stopClock = null;
      liveness?.stop();
      liveness = null;
      mediaQuery?.removeEventListener('change', syncMedia);
      mediaQuery = null;
      planner.picking = null;
      planner.editing = null;
    };
  });

  // The URL moved to a date in another week: load that week. Declared after the mount effect, so on mount it finds
  // the week already set and does nothing. Reads the store untracked: it reacts to the URL only.
  const weekInUrl = $derived(planWeek(loc));
  $effect(() => {
    const monday = weekInUrl;
    untrack(() => {
      if (store.weekStart !== monday) void store.changeWeek(monday);
    });
  });

  // Suggestions take four reads, so they wait for an empty night in view, or a sheet that leads to the picker.
  const suggesting = $derived(
    planner.picking != null ||
      planner.editing != null ||
      (boardForWeek && (isDesktop || loc.view === 'day') && planner.at({ date: inView, meal: 'dinner' }).length === 0),
  );
  $effect(() => {
    const monday = weekInUrl;
    if (suggesting) untrack(() => void cookbook.load(monday));
  });

  $effect(() => {
    void loc.date;
    near = null;
  });

  // Dishes with no photo are drawn as a menu card, which lists what is in them.
  $effect(() => {
    if (!store.board) return;
    cookbook.fetchContents(
      store.board.entries.flatMap((e) => (e.recipe?.recipeType === 'main' && !e.recipe.imagePath && e.mealType === 'dinner' ? [e.recipe.recipeId] : [])),
    );
    pulse.sawBoard(store.board);
  });

  const days = $derived(weekDays(planWeek(loc)));

  // On a phone the week's rows follow once the day is drawn, so they are there before the first tap on Week.
  const week = $derived(isDesktop ? wall : rows);
  const wantsWeek = $derived(isDesktop || loc.view === 'week');
  $effect(() => {
    if (wantsWeek || boardForWeek) void week.load();
  });
</script>

<svelte:head><title>Meal plan</title></svelte:head>

<div class="plan" class:phone={!isDesktop} class:rows={!isDesktop && loc.view === 'week'}>
  <PlanBar
    view={loc.view}
    date={loc.date}
    today={clock.value}
    phone={!isDesktop}
    listing={planner.listing}
    onStep={stepWeek}
    onToday={jumpToToday}
    onViewChange={(view) => view !== loc.view && go({ view, date: loc.date }, { replace: false })}
    onMakeList={() => makeList(planWeek(loc), clock.value)}
  />

  {#if store.error}
    <div class="problem" role="alert">
      <span>{store.error}</span>
      <button type="button" class="b-text" onclick={loadBoard}>Retry</button>
    </div>
  {/if}

  <!--
    Days render only from a board FOR the week on screen: the URL's week, the store's week and the board must agree
    (boardIsForWeek). Otherwise the new week's days would show as empty and fillable while backed by the old week.
  -->
  {#if boardForWeek && (week.view || !wantsWeek)}
    {#if emptyWeek}
      <p class="empty"><b>No meals planned</b> <span>Start with dinner on any day below.</span></p>
    {/if}
    <div class="days">
      {#if isDesktop && wall.view}
        <wall.view weekStart={store.weekStart} date={loc.date} today={clock.value} {meals} onSelect={show} />
      {:else if loc.view === 'week' && rows.view}
        <rows.view weekStart={store.weekStart} today={clock.value} onOpenDay={(date) => go({ view: 'day', date }, { replace: false })} />
      {:else}
        <WeekDeck
          weekStart={store.weekStart}
          date={loc.date}
          today={clock.value}
          {meals}
          onNear={(date) => (near = date)}
          onSettle={show}
        />
      {/if}
    </div>
    {#if !isDesktop}
      <div class="under">
        {#if loc.view === 'day'}
          <DayStrip {days} selected={inView} today={clock.value} onPick={show} />
        {:else}
          <button type="button" class="b-plain" disabled={planner.listing} onclick={() => makeList(planWeek(loc), clock.value)}>Make shopping list</button>
        {/if}
      </div>
    {/if}
  {:else if boardForWeek && week.failed}
    <div class="problem" role="alert">
      <span>Couldn't load the meal plan right now.</span>
      <button type="button" class="b-text" onclick={() => location.reload()}>Retry</button>
    </div>
  {:else if !store.error && (store.loading || store.board)}
    <p class="waiting">Loading the meal plan…</p>
  {:else if !store.error}
    <p class="waiting">No meal plan data.</p>
  {/if}
</div>

<MealSheet {days} today={clock.value} onMoved={show} />
<Picker {days} today={clock.value} onClose={() => (planner.picking = null)} />

<style>
  .plan {
    display: flex;
    flex-direction: column;
    height: calc(100dvh - var(--shell-appbar-height));
    min-height: 640px;
    padding: 6px 24px 20px;
  }
  .plan.phone {
    height: calc(100dvh - var(--dock) - env(safe-area-inset-bottom, 0px));
    min-height: 500px;
    padding: 0;
  }
  /* The week's rows fill the screen, or go on past it and the page scrolls. */
  .plan.rows {
    height: auto;
    min-height: calc(100dvh - var(--dock) - env(safe-area-inset-bottom, 0px));
  }
  .rows .days {
    display: grid;
    min-height: auto;
  }
  .days {
    flex: 1;
    min-height: 0;
  }
  .under {
    flex: none;
    padding: 5px 0;
  }
  .under .b-plain {
    display: flex;
    width: calc(100% - 32px);
    margin: 5px 16px;
  }
  .problem {
    margin-bottom: 8px;
  }
  .empty,
  .waiting {
    margin: 0;
    padding: 2px 16px 12px;
  }
  .phone .empty span {
    display: block;
  }
  .plan:not(.phone) :is(.empty, .waiting) {
    padding: 4px 0 8px;
    font-size: 1.0625rem;
  }
</style>
