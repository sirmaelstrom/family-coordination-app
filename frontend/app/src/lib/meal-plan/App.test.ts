import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { render } from 'svelte/server';

// What the meal plan draws for a URL, a store week and a board (quest 70f237a1, from fca#170's review).
// Three things name a week: the URL (what is on screen), the store (which follows the URL one effect
// later) and the board (which stays the old week's until the new one arrives or fails). Slots may be
// drawn only when all three agree; otherwise a populated day reads as four empty, clickable slots.
//
// These are SERVER renders of the real App template (vitest's `node` environment compiles .svelte for
// the server), so no effect runs: each test sets the store to the state it is about, and the output
// is what the template draws for that state.

const nav = vi.hoisted(() => ({ url: new URL('http://fca.test/meal-plan') }));
vi.mock('$app/state', () => ({
  page: {
    state: {},
    get url() {
      return nav.url;
    },
  },
}));
vi.mock('$app/navigation', () => ({ goto: vi.fn(), beforeNavigate: vi.fn() }));
vi.mock('$app/paths', () => ({ resolve: (path: string) => path }));

import App from './App.svelte';
import { mealPlanStore as store } from './lib/state.svelte';
import type { MealPlanBoardDto, MealPlanEntryDto, ShellContext } from './lib/types';

const W1 = '2026-11-23'; // Mon Nov 23 – Sun Nov 29
const W2 = '2026-11-30'; // Mon Nov 30 – Sun Dec 6
const SUNDAY = '2026-11-29';
const MONDAY = '2026-11-30';

const CTX: ShellContext = {
  householdId: 1,
  userId: 1,
  userName: 'Test Member',
  initials: 'TM',
  pictureUrl: null,
  isSiteAdmin: false,
  listId: null,
  recipeId: null,
};

function dinner(entryId: number, date: string, name: string): MealPlanEntryDto {
  return {
    mealPlanId: 1,
    entryId,
    date,
    mealType: 'dinner',
    recipe: null,
    customMealName: name,
    notes: null,
    servings: null,
    version: 100 + entryId,
  };
}
const boardW1 = (): MealPlanBoardDto => ({
  weekStartDate: W1,
  mealPlanId: 1,
  entries: [dinner(1, SUNDAY, 'Sunday Roast')],
});

/** The store as it stands, drawn for this URL. */
function draw(search: string): string {
  nav.url = new URL(`http://fca.test/meal-plan${search}`);
  return render(App, { props: { ctx: CTX } }).body;
}
/** Meals that offer to be filled: a dinner's "Add dinner", another meal's "Sunday breakfast: Add". */
const emptySlots = (html: string): number => (html.match(/class="add[ "]|aria-label="[^"]*: Add"|aria-label="Add dinner,/g) ?? []).length;
/** Days drawn in any of the three views: the phone's slides, its rows, the desktop's columns. */
const daysDrawn = (html: string): number => (html.match(/<section|<li class="[^"]*"><button/g) ?? []).length;
const LOADING = 'Loading the meal plan…';

describe('meal plan: slots come only from the board for the week on screen', () => {
  let desktop = false;

  beforeEach(() => {
    desktop = false;
    vi.stubGlobal('window', { matchMedia: () => ({ matches: desktop }) });
    store.weekStart = W1;
    store.board = boardW1();
    store.loading = false;
    store.error = null;
  });
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('draws a day from the board for its week', () => {
    const html = draw(`?view=day&date=${SUNDAY}`);
    expect(html).toContain('Sunday Roast');
    expect(daysDrawn(html)).toBe(7);
    expect(emptySlots(html)).toBeGreaterThan(0);
    expect(html).not.toContain(LOADING);
  });

  it('does not draw a day in another week from the board in hand, even before the store has followed the URL', () => {
    // The URL moved to Monday of the next week; the store and its board are still on last week.
    const html = draw(`?view=day&date=${MONDAY}`);
    expect(html).toContain('Nov 30 – Dec 6, 2026');
    expect(html).not.toContain('Sunday Roast');
    expect(emptySlots(html)).toBe(0);
    expect(html).toContain(LOADING);
  });

  it('does not draw another week under the new week label (desktop grid, phone list)', () => {
    for (const isDesktop of [true, false]) {
      desktop = isDesktop;
      const html = draw(`?view=week&date=${MONDAY}`);
      expect(html).toContain('Nov 30 – Dec 6, 2026');
      expect(emptySlots(html)).toBe(0);
      expect(daysDrawn(html)).toBe(0);
      expect(html).not.toContain('Sunday Roast');
      expect(html).toContain(LOADING);
    }
  });

  it('shows the loading text while the other week is being read', () => {
    store.weekStart = W2; // changeWeek has run; the old board is still in hand
    const html = draw(`?view=day&date=${MONDAY}`);
    expect(emptySlots(html)).toBe(0);
    expect(html).toContain(LOADING);
  });

  it('shows the error with Retry, and no slots, when the other week failed to load', () => {
    store.weekStart = W2;
    store.error = "Couldn't load the meal plan right now.";
    const html = draw(`?view=day&date=${MONDAY}`);
    expect(html).toContain("Couldn't load the meal plan right now.");
    expect(html).toMatch(/<button[^>]*>Retry<\/button>/);
    expect(emptySlots(html)).toBe(0);
    expect(html).not.toContain(LOADING);
  });

  it('does not draw an empty day when the URL steps back to the week in hand before the store follows', () => {
    // Sunday → Monday → back to Sunday while Monday's week is still loading: the board is Sunday's
    // week again, but the store still names Monday's.
    store.weekStart = W2;
    const html = draw(`?view=day&date=${SUNDAY}`);
    expect(emptySlots(html)).toBe(0);
    expect(html).toContain(LOADING);
  });
});

// fca#175 (design note fca-175-no-switch-2026-11-20): the week on screen never changes by itself. A
// bare link's day is read once per navigation (TodayClock.linkDay, tested in lib/today.test.ts); the
// ticking `clock.value` drives only the Today marks and Jump to Today. Effects do not run in these server
// renders, so this pins the wiring in the source: the location must not read the ticking clock.
describe('meal plan: no clock tick changes the week on screen', () => {
  const source = Object.values(
    import.meta.glob('./App.svelte', { query: '?raw', import: 'default', eager: true }) as Record<string, string>,
  )[0];
  const loc = /^ {2}let loc = \$derived\((.*)\);$/m.exec(source)?.[1] ?? '';

  it('the location reads the bare link day of this navigation, never the ticking clock', () => {
    expect(loc).toBe('parsePlanLocation(page.url.searchParams, clock.linkDay(page.url), defaultView)');
    expect(loc).not.toMatch(/clock\.value|todayStr\(\)/);
  });

  it('the ticking clock never decides the week: only today marks, jumps to today, and the list from today', () => {
    const lines = source.split('\n').filter((l) => l.includes('clock.value') && !/^\s*(\/\/|\*)/.test(l));
    for (const line of lines) {
      expect(line).toMatch(/today=\{clock\.value\}|makeList\(planWeek\(loc\), clock\.value\)|jumpToToday|date: clock\.value|mondayOf\(clock\.value\) \? clock\.value/);
    }
    expect(lines.length).toBeGreaterThan(3);
    expect(source).toMatch(/function jumpToToday\(\): void \{\s+clock\.sync\(\);[^\n]*\n\s+void go\(\{ view: loc\.view, date: clock\.value \}/);
  });
});
